namespace MusicBeePlugin.Discord
{
  using MusicBeePlugin.Util;
  using System;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.IO;
  using System.IO.Pipes;
  using System.Text;
  using System.Threading;
  using System.Threading.Tasks;

  /// <summary>
  /// Minimal client for the Discord desktop app's local IPC (named pipe) interface.
  /// It only does what DiscoBee needs: handshake, SET_ACTIVITY, ping/pong and reconnecting.
  ///
  /// Wire format: every frame is [int32 opcode][int32 length][UTF-8 JSON], little endian.
  /// </summary>
  internal sealed class DiscordIpcClient : IDisposable
  {
    internal enum Opcode
    {
      Handshake = 0,
      Frame = 1,
      Close = 2,
      Ping = 3,
      Pong = 4,
    }

    private static readonly TimeSpan MinSendInterval = TimeSpan.FromSeconds(1);

    private readonly object _stateLock = new object();
    private readonly object _writeLock = new object();
    private readonly AutoResetEvent _wake = new AutoResetEvent(false);
    private readonly Thread _worker;
    private readonly int _pid;

    private volatile bool _disposed;
    private volatile bool _reconnectRequested;
    private string _applicationId;
    private Stream _pipe;
    private Dictionary<string, object> _desiredActivity;
    private bool _activityDirty;
    private DateTime _lastSend = DateTime.MinValue;
    private TimeSpan _backoff = TimeSpan.FromSeconds(2);

    public DiscordIpcClient()
    {
      try
      {
        _pid = Process.GetCurrentProcess().Id;
      }
      catch
      {
        _pid = 0;
      }

      _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "DiscoBee Discord IPC" };
      _worker.Start();
    }

    /// <summary>Opens pipe number 0..9; returns null when that pipe doesn't exist. Replaceable for tests.</summary>
    internal Func<int, Stream> PipeFactory { get; set; } = OpenNamedPipe;

    public bool IsConnected => _pipe != null;

    /// <summary>Discord username reported by the READY event.</summary>
    public string ConnectedUser { get; private set; }

    /// <summary>Last error Discord sent back (e.g. why a presence was rejected).</summary>
    public string LastError { get; private set; }

    public string ApplicationId
    {
      get => _applicationId;
      set
      {
        if (value == _applicationId)
        {
          return;
        }
        _applicationId = value;
        Reconnect();
      }
    }

    /// <summary>Sets (or with null, clears) the activity. Only the newest value is sent.</summary>
    public void SetActivity(Dictionary<string, object> activity)
    {
      lock (_stateLock)
      {
        _desiredActivity = activity;
        _activityDirty = true;
      }
      _wake.Set();
    }

    public void Reconnect()
    {
      _reconnectRequested = true;
      _backoff = TimeSpan.FromSeconds(2);
      lock (_stateLock)
      {
        _activityDirty = true;
      }
      _wake.Set();
    }

    public void Dispose()
    {
      _disposed = true;
      _wake.Set();
      CloseConnection("plugin closing");
      _worker.Join(TimeSpan.FromSeconds(2));
    }

    private void WorkerLoop()
    {
      while (!_disposed)
      {
        try
        {
          if (_reconnectRequested)
          {
            _reconnectRequested = false;
            CloseConnection("reconnect requested");
          }

          if (_pipe == null)
          {
            if (!TryConnect())
            {
              _wake.WaitOne(_backoff);
              _backoff = TimeSpan.FromSeconds(Math.Min(_backoff.TotalSeconds * 2, 30));
              continue;
            }
            _backoff = TimeSpan.FromSeconds(2);
          }

          Dictionary<string, object> toSend = null;
          var send = false;
          lock (_stateLock)
          {
            if (_activityDirty)
            {
              var wait = MinSendInterval - (DateTime.UtcNow - _lastSend);
              if (wait <= TimeSpan.Zero)
              {
                toSend = _desiredActivity;
                _activityDirty = false;
                send = true;
              }
            }
          }

          if (send)
          {
            SendActivity(toSend);
            _lastSend = DateTime.UtcNow;
            continue;
          }

          bool dirty;
          lock (_stateLock)
          {
            dirty = _activityDirty;
          }
          _wake.WaitOne(dirty ? MinSendInterval : TimeSpan.FromSeconds(30));
        }
        catch (Exception ex)
        {
          Log.Error("Discord connection error", ex);
          CloseConnection("error");
          _wake.WaitOne(_backoff);
        }
      }
    }

    private bool TryConnect()
    {
      var appId = _applicationId;
      if (string.IsNullOrWhiteSpace(appId))
      {
        return false;
      }

      for (var i = 0; i < 10 && !_disposed; i++)
      {
        var pipe = PipeFactory(i);
        if (pipe == null)
        {
          continue;
        }

        try
        {
          WriteFrame(pipe, Opcode.Handshake, Json.Serialize(new Dictionary<string, object> { { "v", 1 }, { "client_id", appId } }));
          var readTask = ReadFrameAsync(pipe);
          if (!readTask.Wait(TimeSpan.FromSeconds(5)))
          {
            Log.Warn($"Discord pipe {i}: no answer to handshake");
            pipe.Dispose();
            continue;
          }

          var (op, payload) = readTask.Result;
          var json = Json.Parse(payload);
          if (op == Opcode.Frame && Json.GetString(json, "evt") == "READY")
          {
            ConnectedUser = Json.GetString(json, "data", "user", "global_name")
              ?? Json.GetString(json, "data", "user", "username");
            LastError = null;
            _pipe = pipe;
            Log.Info($"Connected to Discord (pipe {i}, user {ConnectedUser ?? "?"}, app {appId})");
            lock (_stateLock)
            {
              _activityDirty = _desiredActivity != null || _activityDirty;
            }
            var _ = ReadLoop(pipe);
            return true;
          }

          var message = Json.GetString(json, "message") ?? payload;
          LastError = $"Discord refused the connection: {message}";
          Log.Warn(LastError + (op == Opcode.Close && Json.GetInt(json, 0, "code") == 4000 ? " (check the Discord App ID)" : ""));
          pipe.Dispose();
          if (op == Opcode.Close)
          {
            // e.g. invalid application id; trying other pipes won't help
            _backoff = TimeSpan.FromSeconds(60);
            return false;
          }
        }
        catch (Exception ex)
        {
          Log.Debug($"Discord pipe {i} handshake failed: {ex.Message}");
          pipe.Dispose();
        }
      }

      return false;
    }

    private static Stream OpenNamedPipe(int index)
    {
      NamedPipeClientStream pipe = null;
      try
      {
        // Asynchronous is required so a pending read doesn't block writes on the same handle
        pipe = new NamedPipeClientStream(".", "discord-ipc-" + index, PipeDirection.InOut, PipeOptions.Asynchronous);
        pipe.Connect(150);
        return pipe;
      }
      catch (Exception)
      {
        pipe?.Dispose();
        return null;
      }
    }

    private void SendActivity(Dictionary<string, object> activity)
    {
      var pipe = _pipe;
      if (pipe == null)
      {
        lock (_stateLock)
        {
          _activityDirty = true;
        }
        return;
      }

      var command = new Dictionary<string, object>
      {
        { "cmd", "SET_ACTIVITY" },
        { "args", new Dictionary<string, object> { { "pid", _pid }, { "activity", activity } } },
        { "nonce", Guid.NewGuid().ToString() },
      };
      var json = Json.Serialize(command);
      Log.Debug("SET_ACTIVITY " + json);

      try
      {
        WriteFrame(pipe, Opcode.Frame, json);
      }
      catch (Exception ex)
      {
        Log.Warn("Lost connection to Discord while sending: " + ex.Message);
        CloseConnection("write failed");
        lock (_stateLock)
        {
          _activityDirty = true;
        }
      }
    }

    private async Task ReadLoop(Stream pipe)
    {
      try
      {
        while (!_disposed && ReferenceEquals(pipe, _pipe))
        {
          var (op, payload) = await ReadFrameAsync(pipe).ConfigureAwait(false);
          switch (op)
          {
            case Opcode.Ping:
              WriteFrame(pipe, Opcode.Pong, payload);
              break;
            case Opcode.Close:
              Log.Warn("Discord closed the connection: " + payload);
              CloseConnection("closed by Discord");
              return;
            case Opcode.Frame:
              try
              {
                HandleFrame(payload);
              }
              catch (Exception ex)
              {
                Log.Debug("Could not read a message from Discord: " + ex.Message);
              }
              break;
          }
        }
      }
      catch (Exception ex)
      {
        if (!_disposed && ReferenceEquals(pipe, _pipe))
        {
          Log.Info("Discord connection ended: " + ex.Message);
          CloseConnection("read failed");
          lock (_stateLock)
          {
            _activityDirty = _desiredActivity != null;
          }
          _wake.Set();
        }
      }
    }

    private void HandleFrame(string payload)
    {
      var json = Json.Parse(payload);
      if (Json.GetString(json, "evt") == "ERROR")
      {
        var message = Json.GetString(json, "data", "message") ?? payload;
        LastError = $"Discord rejected the presence: {message}";
        Log.Warn(LastError);
      }
      else if (Json.GetString(json, "cmd") == "SET_ACTIVITY")
      {
        LastError = null;
        Log.Debug("Presence accepted by Discord");
      }
    }

    private void CloseConnection(string reason)
    {
      var pipe = Interlocked.Exchange(ref _pipe, null);
      if (pipe == null)
      {
        return;
      }
      Log.Debug("Closing Discord connection: " + reason);
      try
      {
        lock (_writeLock)
        {
          pipe.Dispose();
        }
      }
      catch
      {
        // ignored
      }
    }

    private void WriteFrame(Stream stream, Opcode op, string json)
    {
      var payload = Encoding.UTF8.GetBytes(json ?? "");
      var buffer = new byte[8 + payload.Length];
      BitConverter.GetBytes((int)op).CopyTo(buffer, 0);
      BitConverter.GetBytes(payload.Length).CopyTo(buffer, 4);
      payload.CopyTo(buffer, 8);
      lock (_writeLock)
      {
        stream.Write(buffer, 0, buffer.Length);
        stream.Flush();
      }
    }

    internal static async Task<(Opcode op, string payload)> ReadFrameAsync(Stream stream)
    {
      var header = await ReadExactlyAsync(stream, 8).ConfigureAwait(false);
      var op = (Opcode)BitConverter.ToInt32(header, 0);
      var length = BitConverter.ToInt32(header, 4);
      if (length < 0 || length > 16 * 1024 * 1024)
      {
        throw new InvalidDataException("Bad frame length " + length);
      }
      var body = length == 0 ? new byte[0] : await ReadExactlyAsync(stream, length).ConfigureAwait(false);
      return (op, Encoding.UTF8.GetString(body));
    }

    private static async Task<byte[]> ReadExactlyAsync(Stream stream, int count)
    {
      var buffer = new byte[count];
      var read = 0;
      while (read < count)
      {
        var n = await stream.ReadAsync(buffer, read, count - read).ConfigureAwait(false);
        if (n <= 0)
        {
          throw new EndOfStreamException("Pipe closed");
        }
        read += n;
      }
      return buffer;
    }

  }
}
