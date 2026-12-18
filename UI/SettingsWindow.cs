namespace MusicBeePlugin.UI
{
  using System;
  using System.Drawing;
  using System.Linq;
  using System.Windows.Forms;

  /// <summary>
  /// Settings dialog. The top half looks like a Discord activity card so it's clear which
  /// text ends up where; everything is laid out with auto-sizing tables so it scales with DPI.
  /// </summary>
  public class SettingsWindow : Form
  {
    private static readonly Color CardBack = Color.FromArgb(43, 45, 49);
    private static readonly Color FieldBack = Color.FromArgb(30, 31, 34);
    private static readonly Color FieldText = Color.FromArgb(219, 222, 225);
    private static readonly Color Caption = Color.FromArgb(148, 155, 164);
    private static readonly Color Blurple = Color.FromArgb(88, 101, 242);
    private static readonly Color ErrorBack = Color.FromArgb(255, 205, 210);

    private readonly Plugin _parent;
    private readonly Settings _settings;
    private PlaceholderTableWindow _placeholderTableWindow;
    private readonly ToolTip _toolTip = new ToolTip { AutoPopDelay = 15000 };

    private Label _cardHeader;
    private TextBox _details;
    private TextBox _state;
    private TextBox _trackNo;
    private TextBox _trackCount;
    private TextBox _largeText;
    private TextBox _smallText;
    private CheckBox _showButton;
    private TextBox _buttonLabel;
    private TextBox _buttonUrl;

    private ComboBox _activityType;
    private ComboBox _statusDisplay;
    private ComboBox _coverSource;
    private ComboBox _uploadHost;
    private TextBox _appId;
    private TextBox _logoUrl;
    private TextBox _separators;

    private CheckBox _whenStopped;
    private CheckBox _showTime;
    private CheckBox _remaining;
    private CheckBox _playStateIcon;
    private CheckBox _onlyWhenNotPlaying;
    private CheckBox _textOnly;
    private CheckBox _detailedLog;

    public SettingsWindow(Plugin parent, Settings settings)
    {
      _parent = parent;
      _settings = settings;

      SuspendLayout();
      // sizes below are written for 96 DPI; WinForms scales them for the actual screen
      AutoScaleDimensions = new SizeF(96F, 96F);
      AutoScaleMode = AutoScaleMode.Dpi;
      Text = "DiscoBee Settings (v" + parent.GetVersionString() + ")";
      Font = SystemFonts.MessageBoxFont;
      FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false;
      MinimizeBox = false;
      ShowIcon = false;
      StartPosition = FormStartPosition.CenterScreen;
      AutoSize = true;
      AutoSizeMode = AutoSizeMode.GrowAndShrink;
      BackColor = Color.White;

      BuildUi();
      ResumeLayout(false);
      PerformLayout();
      LoadValues();

      FormClosing += (s, e) =>
      {
        if (e.CloseReason == CloseReason.UserClosing)
        {
          e.Cancel = true;
          Hide();
        }
      };
      VisibleChanged += (s, e) =>
      {
        if (Visible)
        {
          LoadValues();
        }
      };
    }

    #region Layout

    private void BuildUi()
    {
      var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(0), Margin = new Padding(0) };
      root.Controls.Add(BuildCard());
      root.Controls.Add(BuildOptions());
      root.Controls.Add(BuildButtons());
      Controls.Add(root);
    }

    private Control BuildCard()
    {
      var card = new TableLayoutPanel
      {
        BackColor = CardBack,
        ColumnCount = 2,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        Padding = new Padding(14, 12, 14, 12),
        Margin = new Padding(0),
      };
      card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
      card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

      _cardHeader = new Label { AutoSize = true, ForeColor = Color.White, Font = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) };
      card.Controls.Add(_cardHeader, 0, 0);
      card.SetColumnSpan(_cardHeader, 2);

      // left: the "album cover" with its hover texts
      var cover = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Blurple, Padding = new Padding(6), Margin = new Padding(0, 0, 12, 0) };
      cover.Controls.Add(CardCaption("Cover hover text", true));
      _largeText = CardField(150);
      cover.Controls.Add(_largeText);
      cover.Controls.Add(CardCaption("Icon hover text", true));
      _smallText = CardField(150);
      cover.Controls.Add(_smallText);
      card.Controls.Add(cover, 0, 1);

      // right: the two text lines and the track counter
      var lines = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
      lines.Controls.Add(CardCaption("Line 1 (details)"));
      _details = CardField(440);
      lines.Controls.Add(_details);
      lines.Controls.Add(CardCaption("Line 2 (state)"));
      _state = CardField(440);
      lines.Controls.Add(_state);

      var counter = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
      counter.Controls.Add(CardCaption("Track", false, new Padding(0, 6, 4, 0)));
      _trackNo = CardField(95);
      counter.Controls.Add(_trackNo);
      counter.Controls.Add(CardCaption("of", false, new Padding(4, 6, 4, 0)));
      _trackCount = CardField(95);
      counter.Controls.Add(_trackCount);
      lines.Controls.Add(counter);
      card.Controls.Add(lines, 1, 1);

      // bottom: optional button
      var button = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 10, 0, 0) };
      _showButton = new CheckBox { Text = "Show a button on the profile", AutoSize = true, ForeColor = FieldText, Margin = new Padding(0, 0, 0, 4) };
      button.Controls.Add(_showButton, 0, 0);
      button.SetColumnSpan(_showButton, 2);
      button.Controls.Add(CardCaption("Button text"), 0, 1);
      button.Controls.Add(CardCaption("Button link (placeholders allowed)"), 1, 1);
      _buttonLabel = CardField(150);
      _buttonLabel.MaxLength = 32;
      button.Controls.Add(_buttonLabel, 0, 2);
      _buttonUrl = CardField(452);
      button.Controls.Add(_buttonUrl, 1, 2);
      card.Controls.Add(button, 0, 2);
      card.SetColumnSpan(button, 2);

      _showButton.CheckedChanged += (s, e) => ValidateInputs(false);
      _buttonUrl.TextChanged += (s, e) => ValidateInputs(false);

      _toolTip.SetToolTip(_details, "Placeholders like [TrackTitle], [Artist], [Album] are replaced with the playing song's tags. Click Placeholders to see them all.");
      _toolTip.SetToolTip(_state, "Placeholders like [TrackTitle], [Artist], [Album] are replaced with the playing song's tags. Click Placeholders to see them all.");
      _toolTip.SetToolTip(_trackNo, "Shown as \"(3 of 12)\". Leave the defaults or clear both to hide it.");
      return card;
    }

    private Control BuildOptions()
    {
      var options = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 4), Margin = new Padding(0) };

      var left = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 18, 0) };
      _activityType = Combo("Listening to", "Playing");
      AddRow(left, "Activity type:", _activityType, "\"Listening to\" shows a progress bar like Spotify does.");
      _statusDisplay = Combo("App name", "Line 2 (state)", "Line 1 (details)");
      AddRow(left, "Member list shows:", _statusDisplay, "What appears after \"Listening to\" in the server member list and DMs.");
      _coverSource = Combo("Look up online, then upload", "Upload my artwork only", "Look up online only", "Off (logo only)");
      AddRow(left, "Album covers:", _coverSource,
        "Look up online: finds the cover on iTunes, Deezer or MusicBrainz by artist and album (nothing is uploaded).\n" +
        "Upload: if no match is found, MusicBee's own artwork is shrunk to 512px and uploaded so Discord can show it.");
      _uploadHost = Combo("Catbox (permanent)", "Litterbox (deleted after 72h)");
      AddRow(left, "Upload covers to:", _uploadHost, "Where your own artwork is uploaded when it can't be found online. Both are free and need no account.");
      _appId = new TextBox { Width = 250 };
      AddRow(left, "Discord App ID:", _appId, "Leave empty to use the default app (shown as \"MusicBee\").\nCreate your own app at discord.com/developers to change that name.");
      _logoUrl = new TextBox { Width = 250 };
      AddRow(left, "Logo image URL:", _logoUrl, "Optional https link to an image shown when there's no cover. Empty = MusicBee logo.");
      _separators = new TextBox { Width = 250 };
      AddRow(left, "Separators:", _separators, "Characters removed from the start/end of a line when a placeholder is empty, e.g. the \" - \" in \"[Artist] - [Album]\".");

      var right = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
      _whenStopped = Check(right, "Keep showing while paused or stopped");
      _showTime = Check(right, "Show time / progress bar");
      _remaining = Check(right, "Show time left instead of elapsed (Playing only)");
      _playStateIcon = Check(right, "Show play/pause icon on the cover");
      _onlyWhenNotPlaying = Check(right, "Only when paused or stopped", 20);
      _textOnly = Check(right, "No images at all (text only)");
      _detailedLog = Check(right, "Detailed log (for troubleshooting)");

      _activityType.SelectedIndexChanged += (s, e) => UpdateDependentControls();
      _coverSource.SelectedIndexChanged += (s, e) => UpdateDependentControls();
      _playStateIcon.CheckedChanged += (s, e) => UpdateDependentControls();
      _showTime.CheckedChanged += (s, e) => UpdateDependentControls();
      _textOnly.CheckedChanged += (s, e) => UpdateDependentControls();
      _appId.TextChanged += (s, e) => { ValidateInputs(false); UpdateDependentControls(); };
      _logoUrl.TextChanged += (s, e) => ValidateInputs(false);

      options.Controls.Add(left, 0, 0);
      options.Controls.Add(right, 1, 0);
      return options;
    }

    private Control BuildButtons()
    {
      var bar = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 10), Margin = new Padding(0) };
      bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
      bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

      var leftButtons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
      leftButtons.Controls.Add(MakeButton("Placeholders", (s, e) => ShowPlaceholders()));
      leftButtons.Controls.Add(MakeButton("Open log", (s, e) => _parent.OpenLog()));

      var rightButtons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Right, Margin = new Padding(0) };
      var save = MakeButton("Save and close", (s, e) => SaveAndClose());
      rightButtons.Controls.Add(save);
      rightButtons.Controls.Add(MakeButton("Restore defaults", (s, e) => RestoreDefaults()));
      AcceptButton = save;

      bar.Controls.Add(leftButtons, 0, 0);
      bar.Controls.Add(rightButtons, 1, 0);
      return bar;
    }

    private Label CardCaption(string text, bool onCover = false, Padding? margin = null)
    {
      return new Label
      {
        Text = text,
        AutoSize = true,
        ForeColor = onCover ? Color.FromArgb(224, 227, 255) : Caption,
        Margin = margin ?? new Padding(0, 4, 0, 1),
      };
    }

    private static TextBox CardField(int width)
    {
      return new TextBox
      {
        Width = width,
        BackColor = FieldBack,
        ForeColor = FieldText,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 0, 0, 2),
      };
    }

    private static ComboBox Combo(params string[] items)
    {
      var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
      combo.Items.AddRange(items.Cast<object>().ToArray());
      return combo;
    }

    private void AddRow(TableLayoutPanel table, string label, Control control, string tip)
    {
      var row = table.RowCount++;
      var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 3) };
      control.Margin = new Padding(0, 2, 0, 3);
      table.Controls.Add(l, 0, row);
      table.Controls.Add(control, 1, row);
      _toolTip.SetToolTip(l, tip);
      _toolTip.SetToolTip(control, tip);
    }

    private static CheckBox Check(Control parent, string text, int indent = 0)
    {
      var box = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(indent, 3, 0, 3) };
      parent.Controls.Add(box);
      return box;
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
      var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6, 2, 6, 2), Margin = new Padding(3), UseVisualStyleBackColor = true };
      button.Click += onClick;
      return button;
    }

    #endregion

    private void LoadValues()
    {
      _details.Text = _settings.PresenceDetails;
      _state.Text = _settings.PresenceState;
      _trackNo.Text = _settings.PresenceTrackNo;
      _trackCount.Text = _settings.PresenceTrackCnt;
      _largeText.Text = _settings.LargeImageText;
      _smallText.Text = _settings.SmallImageText;
      _showButton.Checked = _settings.ShowButton;
      _buttonLabel.Text = _settings.ButtonLabel;
      _buttonUrl.Text = _settings.ButtonUrl;

      _activityType.SelectedIndex = Clamp(_settings.ActivityType, _activityType);
      _statusDisplay.SelectedIndex = Clamp(_settings.StatusDisplay, _statusDisplay);
      _coverSource.SelectedIndex = Clamp(_settings.CoverSource, _coverSource);
      _uploadHost.SelectedIndex = Clamp(_settings.UploadHost, _uploadHost);
      _appId.Text = _settings.UsesDefaultAppId ? "" : _settings.DiscordAppId;
      _logoUrl.Text = _settings.LogoImageUrl;
      _separators.Text = _settings.Separator;

      _whenStopped.Checked = _settings.UpdatePresenceWhenStopped;
      _showTime.Checked = _settings.ShowTime;
      _remaining.Checked = _settings.ShowRemainingTime;
      _playStateIcon.Checked = _settings.ShowPlayState;
      _onlyWhenNotPlaying.Checked = _settings.ShowOnlyNonPlayingState;
      _textOnly.Checked = _settings.TextOnly;
      _detailedLog.Checked = _settings.DetailedLog;

      UpdateDependentControls();
      ValidateInputs(false);
    }

    private static int Clamp(int value, ComboBox combo) => Math.Max(0, Math.Min(combo.Items.Count - 1, value));

    private void UpdateDependentControls()
    {
      var appName = string.IsNullOrWhiteSpace(_appId.Text) ? "MusicBee" : "your Discord app";
      _cardHeader.Text = (_activityType.SelectedIndex == 1 ? "Playing " : "Listening to ") + appName;

      var images = !_textOnly.Checked;
      _remaining.Enabled = _showTime.Checked && _activityType.SelectedIndex == 1;
      _playStateIcon.Enabled = images;
      _onlyWhenNotPlaying.Enabled = images && _playStateIcon.Checked;
      _coverSource.Enabled = images;
      _uploadHost.Enabled = images && (_coverSource.SelectedIndex == 0 || _coverSource.SelectedIndex == 1);
      _logoUrl.Enabled = images;
      _largeText.Enabled = images;
      _smallText.Enabled = images && _playStateIcon.Checked;
    }

    private bool ValidateInputs(bool focusFirstError)
    {
      Control firstError = null;

      void Mark(Control c, bool ok, Color normal)
      {
        c.BackColor = ok ? normal : ErrorBack;
        if (!ok && firstError == null)
        {
          firstError = c;
        }
      }

      var id = _appId.Text.Trim();
      Mark(_appId, id.Length == 0 || (id.Length >= 17 && id.Length <= 20 && id.All(char.IsDigit)), SystemColors.Window);
      var logo = _logoUrl.Text.Trim();
      Mark(_logoUrl, logo.Length == 0 || (ValidationHelpers.ValidateUri(logo) && logo.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && logo.Length <= 256), SystemColors.Window);
      Mark(_buttonUrl, !_showButton.Checked || ValidationHelpers.ValidateUri(_buttonUrl.Text.Trim()), FieldBack);
      if (_buttonUrl.BackColor == ErrorBack)
      {
        _buttonUrl.ForeColor = Color.Black;
      }
      else
      {
        _buttonUrl.ForeColor = FieldText;
      }

      if (firstError != null && focusFirstError)
      {
        firstError.Focus();
      }
      return firstError == null;
    }

    private void ShowPlaceholders()
    {
      if (_placeholderTableWindow == null || _placeholderTableWindow.IsDisposed)
      {
        _placeholderTableWindow = new PlaceholderTableWindow();
      }
      _placeholderTableWindow.UpdateTable(_parent.GenerateMetaDataDictionary());
      if (!_placeholderTableWindow.Visible)
      {
        _placeholderTableWindow.Show(this);
      }
      _placeholderTableWindow.BringToFront();
    }

    private void RestoreDefaults()
    {
      var answer = MessageBox.Show(this, "Reset all DiscoBee settings to their defaults?", "DiscoBee", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
      if (answer != DialogResult.Yes)
      {
        return;
      }
      _settings.Clear();
      _settings.Save();
      LoadValues();
    }

    private void SaveAndClose()
    {
      if (!ValidateInputs(true))
      {
        return;
      }

      _settings.PresenceDetails = _details.Text;
      _settings.PresenceState = _state.Text;
      _settings.PresenceTrackNo = _trackNo.Text;
      _settings.PresenceTrackCnt = _trackCount.Text;
      _settings.LargeImageText = _largeText.Text;
      _settings.SmallImageText = _smallText.Text;
      _settings.ShowButton = _showButton.Checked;
      _settings.ButtonLabel = _buttonLabel.Text;
      _settings.ButtonUrl = _buttonUrl.Text.Trim();

      _settings.ActivityType = _activityType.SelectedIndex;
      _settings.StatusDisplay = _statusDisplay.SelectedIndex;
      _settings.CoverSource = _coverSource.SelectedIndex;
      _settings.UploadHost = _uploadHost.SelectedIndex;
      _settings.DiscordAppId = _appId.Text;
      _settings.LogoImageUrl = _logoUrl.Text;
      _settings.Separator = _separators.Text;

      _settings.UpdatePresenceWhenStopped = _whenStopped.Checked;
      _settings.ShowTime = _showTime.Checked;
      _settings.ShowRemainingTime = _remaining.Checked;
      _settings.ShowPlayState = _playStateIcon.Checked;
      _settings.ShowOnlyNonPlayingState = _onlyWhenNotPlaying.Checked;
      _settings.TextOnly = _textOnly.Checked;
      _settings.DetailedLog = _detailedLog.Checked;

      _settings.Save();
      Hide();
    }
  }
}
