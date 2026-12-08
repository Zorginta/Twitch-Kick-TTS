using TwitchTtsApp;
using PollyVoiceOption = TwitchTtsApp.TtsEngine.PollyVoiceOption;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Drawing.Text;
using System.ComponentModel;
using System.Globalization;
using System.Net.Sockets;
using Microsoft.Win32;

namespace TwitchTtsGui;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var instanceMutex = new Mutex(
            initiallyOwned: true, "Local\\NowPlayingTTS", out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "TTS ya está abierto. Usá la ventana existente en lugar de iniciar otra.",
                "TTS",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        try
        {
            Application.Run(new MainForm());
        }
        finally
        {
            instanceMutex.ReleaseMutex();
        }
    }
}

internal sealed class MainForm : Form
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly AppConfig config = AppConfig.Load();
    private readonly AppConfig.AwsSecret secret;
    private readonly TtsUsageTracker usageTracker;
    private readonly TtsEngine engine;
    private readonly TtsQueue queue;
    private readonly TwitchOAuthService oauth;
    private readonly TwitchEventSubSource channelPoints;
    private readonly KickRelayClient kick;
    private readonly NotifyIcon tray;
    private readonly TwitchChatSource twitch;
    private readonly LocalServer server;
    private readonly Panel pageHost = new();
    private readonly FlowLayoutPanel navigation = new();
    private readonly TableLayoutPanel pageHeader = new();
    private readonly Label pageTitleLabel = new();
    private readonly Label pageSubtitleLabel = new();
    private Button? themeToggleButton;
    private readonly List<(Panel Page, Button Button)> pages = [];
    private readonly ThemedComboBox ttsProviderList = new();
    private readonly ThemedComboBox windowsVoiceList = new();
    private readonly TextBox fishAudioApiKey = new();
    private readonly ThemedComboBox fishAudioVoiceList = new();
    private readonly ThemedComboBox fishAudioModelList = new();
    private readonly NumericInput fishAudioSpeed = new();
    private readonly TextBox elevenLabsApiKey = new();
    private readonly ThemedComboBox elevenLabsVoiceList = new();
    private readonly ThemedComboBox elevenLabsModelList = new();
    private readonly NumericInput elevenLabsStability = new();
    private readonly NumericInput elevenLabsSimilarity = new();
    private readonly NumericInput elevenLabsStyle = new();
    private readonly NumericInput elevenLabsSpeed = new();
    private readonly CheckBox elevenLabsSpeakerBoost = new();
    private readonly TextBox ttsMonsterApiKey = new();
    private readonly ThemedComboBox ttsMonsterVoiceList = new();
    private readonly ThemedComboBox voiceList = new();
    private readonly ThemedComboBox regionList = new();
    private readonly ThemedComboBox engineList = new();
    private readonly ThemedComboBox audioOutputList = new();
    private readonly StatusStrip statusStrip = new();
    private readonly ToolStripStatusLabel statusLabel = new();
    private readonly ToolStripStatusLabel awsStatusLabel = new();
    private readonly DataGridView usageGrid = new();
    private readonly DataGridView balanceGrid = new();
    private readonly ThemedComboBox usageProviderList = new();
    private readonly NumericInput usageMonthlyLimit = new();
    private readonly Label usageWarningLabel = new();
    private readonly Label balanceStatusLabel = new();
    private readonly Label fallbackSummary = new();
    private readonly Label windowsVoiceStatus = new();
    private readonly TextBox channel = new();
    private readonly CheckBox enableChannelPointsTts = new();
    private readonly TextBox rewardTitle = new();
    private readonly NumericInput rewardCost = new();
    private readonly ThemedComboBox rewardCooldownMode = new();
    private readonly NumericInput rewardCooldownSeconds = new();
    private readonly TextBox command = new();
    private readonly NumericInput cooldown = new();
    private readonly TextBox accessKey = new();
    private readonly TextBox secretKey = new();
    private readonly NumericInput maxCharacters = new();
    private readonly NumericInput volume = new();
    private readonly NumericInput monthlyLimit = new();
    private readonly TextBox blockedWords = new();
    private readonly TextBox blockedUsers = new();
    private readonly TextBox ignoredBots = new();
    private readonly TextBox simulationText = new();
    private readonly ListBox queueList = new();
    private static readonly FallbackProviderOption[] fallbackProviderOptions =
    [
        new(TtsProvider.AmazonPolly, "Amazon Polly"),
        new(TtsProvider.Windows, "Windows (local)"),
        new(TtsProvider.FishAudio, "Fish Audio"),
        new(TtsProvider.ElevenLabs, "ElevenLabs"),
        new(TtsProvider.TtsMonster, "TTS.Monster")
    ];
    private static bool useDarkTheme;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const uint DwmColorDefault = 0xFFFFFFFF;
    private static class UiColors
    {
        public static Color Background => useDarkTheme
            ? Color.FromArgb(18, 19, 27)
            : Color.FromArgb(243, 244, 250);
        public static Color Surface => useDarkTheme
            ? Color.FromArgb(26, 28, 40)
            : Color.White;
        public static Color RaisedSurface => useDarkTheme
            ? Color.FromArgb(38, 41, 58)
            : Color.FromArgb(236, 238, 247);
        public static Color Input => useDarkTheme
            ? Color.FromArgb(15, 16, 24)
            : Color.FromArgb(247, 248, 252);
        public static Color Text => useDarkTheme
            ? Color.FromArgb(236, 237, 245)
            : Color.FromArgb(28, 30, 46);
        public static Color Muted => useDarkTheme
            ? Color.FromArgb(160, 164, 186)
            : Color.FromArgb(98, 102, 126);
        public static Color Accent => useDarkTheme
            ? Color.FromArgb(167, 139, 250)
            : Color.FromArgb(98, 70, 214);
        public static Color AccentHover => useDarkTheme
            ? Color.FromArgb(192, 171, 255)
            : Color.FromArgb(80, 54, 190);
        public static Color SelectedNavigation => useDarkTheme
            ? Color.FromArgb(44, 38, 74)
            : Color.FromArgb(236, 231, 254);
        public static Color Border => useDarkTheme
            ? Color.FromArgb(54, 57, 79)
            : Color.FromArgb(214, 217, 231);
        public static Color PrimaryText => useDarkTheme
            ? Color.FromArgb(22, 14, 46)
            : Color.White;
        public static Color Success => useDarkTheme
            ? Color.FromArgb(110, 214, 150)
            : Color.FromArgb(22, 128, 70);
        public static Color Warning => useDarkTheme
            ? Color.FromArgb(248, 204, 112)
            : Color.FromArgb(143, 94, 0);
        public static Color Error => useDarkTheme
            ? Color.FromArgb(255, 139, 145)
            : Color.FromArgb(176, 40, 47);
    }
    private static readonly string uiFontFamily = GetUiFontFamily();
    private static readonly Dictionary<(float Size, FontStyle Style), Font> fontCache = new();

    private static Font UiFont(float size, FontStyle style = FontStyle.Regular)
    {
        var key = (size, style);
        if (!fontCache.TryGetValue(key, out var font))
        {
            font = new Font(uiFontFamily, size, style);
            fontCache[key] = font;
        }

        return font;
    }

    private readonly object cooldownNoticesLock = new();
    private readonly Queue<string> cooldownNotices = new();
    private readonly object rewardCooldownsLock = new();
    private readonly Dictionary<string, DateTime> rewardCooldowns = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly System.Windows.Forms.Timer refreshTimer = new();
    private readonly CheckBox revealAwsKeys = new();
    private bool updatingEngineList;
    private bool twitchConnected;
    private bool twitchConnecting;
    private bool twitchDisconnecting;
    private Button? connectTwitchButton;
    private Button? connectKickButton;
    private Button? createTtsRewardButton;
    private readonly Label twitchStatusLabel = new();
    private readonly Label kickStatusLabel = new();
    private readonly Label queueEmptyLabel = new();

    public MainForm()
    {
        useDarkTheme = config.UseDarkTheme;
        secret = SecretProtector.Load();
        usageTracker = new TtsUsageTracker();
        usageTracker.PersistenceFailed += ex =>
            SetStatusFromAnyThread($"Consumo: no se pudo guardar el registro ({ex.Message})");
        engine = new TtsEngine(config, secret, usageTracker);
        oauth = new TwitchOAuthService(config, secret);
        queue = new TtsQueue(config, engine);
        engine.FallbackUsed += (primary, fallback) =>
            SetStatusFromAnyThread(
                $"TTS: cuota de {GetProviderName(primary)} agotada; se usó {GetProviderName(fallback)}.");
        channelPoints = new TwitchEventSubSource(
            config, secret, oauth, HandleRewardRedemptionAsync);
        queue.PlaybackError += ex =>
            SetStatusFromAnyThread($"Audio: no se pudo reproducir ({ex.Message})");
        channelPoints.StatusChanged += SetStatusFromAnyThread;

        async Task HandleMessage(string user, string message)
        {
            try
            {
                await HandleChatMessageAsync(config, queue, user, message, cancellation.Token,
                    text => AddCooldownNotice(user, text));
            }
            catch (Exception ex)
            {
                SetStatusFromAnyThread($"TTS: no se pudo procesar el mensaje ({ex.Message})");
            }
        }

        twitch = new TwitchChatSource(config, secret, oauth, HandleMessage);
        kick = new KickRelayClient(secret, HandleMessage);
        server = new LocalServer(config, queue, HandleMessage);
        kick.StatusChanged += message =>
        {
            SetStatusFromAnyThread(message);
            if (!IsDisposed && IsHandleCreated)
                BeginInvoke((MethodInvoker)(() => UpdateKickConnectionButton()));
        };
        twitch.StatusChanged += message =>
        {
            if (!IsDisposed && IsHandleCreated)
                BeginInvoke((MethodInvoker)(() =>
                {
                    statusLabel.Text = message;
                    twitchConnected = message.StartsWith(
                        "Twitch: conectado a #", StringComparison.OrdinalIgnoreCase);
                    twitchConnecting = message.StartsWith(
                        "Twitch: conectando a #", StringComparison.OrdinalIgnoreCase);
                    UpdateTwitchConnectionButton();
                }));
        };
        Shown += (_, _) => ApplyWindowTheme();
        var wheelFilter = new WheelScrollFilter(this);
        Application.AddMessageFilter(wheelFilter);
        FormClosed += (_, _) => Application.RemoveMessageFilter(wheelFilter);

        Text = "TTS";
        MinimumSize = new Size(800, 580);
        var workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 980, 720);
        Size = new Size(
            Math.Clamp(config.WindowWidth, MinimumSize.Width, Math.Max(MinimumSize.Width, workingArea.Width)),
            Math.Clamp(config.WindowHeight, MinimumSize.Height, Math.Max(MinimumSize.Height, workingArea.Height)));
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = UiColors.Background;
        ForeColor = UiColors.Text;
        Font = UiFont(10.5f);

        pageHost.Dock = DockStyle.Fill;
        pageHost.BackColor = UiColors.Background;
        pageHost.Margin = Padding.Empty;
        navigation.Dock = DockStyle.Fill;
        navigation.FlowDirection = FlowDirection.TopDown;
        navigation.WrapContents = false;
        navigation.AutoScroll = true;
        navigation.Padding = new Padding(0, 8, 0, 0);
        navigation.BackColor = UiColors.Surface;
        navigation.Tag = "surface";

        var pageDefinitions = new[]
        {
            CreateConnectionsPage(),
            CreateTwitchPage(),
            CreateAwsPage(),
            CreateAudioPage(),
            CreateRulesPage(),
            CreateQueuePage(),
            CreateUsagePage()
        };
        foreach (var page in pageDefinitions)
        {
            var button = new Button
            {
                Text = page.Tag?.ToString() ?? "",
                Width = 160,
                Height = 42,
                Margin = new Padding(0, 0, 0, 4),
                Padding = new Padding(14, 0, 10, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                BackColor = UiColors.Surface,
                ForeColor = UiColors.Muted
            };
            button.FlatAppearance.BorderSize = 0;
            button.Paint += (_, e) =>
            {
                if (!page.Visible)
                    return;
                using var indicator = new SolidBrush(UiColors.Accent);
                e.Graphics.FillRectangle(indicator, 0, 9, 3, button.Height - 18);
            };
            button.Click += (_, _) => SelectPage(page);
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            pageHost.Controls.Add(page);
            navigation.Controls.Add(button);
            pages.Add((page, button));
        }

        var sidebar = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 20, 16, 16),
            BackColor = UiColors.Surface,
            Tag = "surface"
        };
        var brand = new Panel
        {
            Dock = DockStyle.Top,
            Height = 70,
            BackColor = UiColors.Surface,
            Tag = "surface"
        };
        var brandTitle = new Label
        {
            Text = "TTS",
            Dock = DockStyle.Top,
            Height = 25,
            Margin = Padding.Empty,
            Padding = new Padding(14, 0, 0, 0),
            TextAlign = ContentAlignment.MiddleLeft,
            Font = UiFont(12.5f, FontStyle.Bold),
            ForeColor = UiColors.Text,
            Tag = "brandTitle"
        };
        var brandSubtitle = new Label
        {
            Text = "TEXT TO SPEECH",
            Dock = DockStyle.Top,
            Height = 20,
            Margin = Padding.Empty,
            Padding = new Padding(14, 0, 0, 0),
            TextAlign = ContentAlignment.MiddleLeft,
            Font = UiFont(9.5f, FontStyle.Bold),
            ForeColor = UiColors.Muted,
            Tag = "brandSubtitle"
        };
        brand.Controls.Add(brandSubtitle);
        brand.Controls.Add(brandTitle);
        themeToggleButton = CreateButton("");
        themeToggleButton.Dock = DockStyle.Bottom;
        themeToggleButton.MinimumSize = new Size(184, 40);
        themeToggleButton.Width = 184;
        themeToggleButton.Height = 40;
        themeToggleButton.Margin = Padding.Empty;
        themeToggleButton.Click += (_, _) => ToggleTheme();
        sidebar.Controls.Add(navigation);
        sidebar.Controls.Add(brand);
        sidebar.Controls.Add(themeToggleButton);
        sidebar.Controls.Add(new Label
        {
            Text = $"Versión {GetAppVersion()}",
            AutoSize = false,
            Dock = DockStyle.Bottom,
            Height = 30,
            TextAlign = ContentAlignment.MiddleCenter,
            Tag = "hint"
        });

        var contentLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = UiColors.Background,
            Margin = Padding.Empty
        };
        contentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        contentLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        contentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

        pageHeader.Dock = DockStyle.Fill;
        pageHeader.ColumnCount = 1;
        pageHeader.RowCount = 2;
        pageHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pageHeader.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        pageHeader.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        pageHeader.Padding = new Padding(PageMargin, 16, PageMargin, 4);
        pageHeader.Margin = Padding.Empty;
        pageHeader.BackColor = UiColors.Background;
        pageTitleLabel.Dock = DockStyle.Fill;
        pageTitleLabel.AutoSize = false;
        pageTitleLabel.Height = 44;
        pageTitleLabel.Margin = Padding.Empty;
        pageTitleLabel.TextAlign = ContentAlignment.MiddleLeft;
        pageTitleLabel.Font = UiFont(22f, FontStyle.Bold);
        pageTitleLabel.ForeColor = UiColors.Text;
        pageTitleLabel.Tag = "pageTitle";
        pageSubtitleLabel.Dock = DockStyle.Fill;
        pageSubtitleLabel.AutoSize = false;
        pageSubtitleLabel.Height = 24;
        pageSubtitleLabel.Margin = Padding.Empty;
        pageSubtitleLabel.TextAlign = ContentAlignment.MiddleLeft;
        pageSubtitleLabel.Font = UiFont(10.5f);
        pageSubtitleLabel.ForeColor = UiColors.Muted;
        pageSubtitleLabel.Tag = "pageSubtitle";
        pageHeader.Controls.Add(pageTitleLabel, 0, 0);
        pageHeader.Controls.Add(pageSubtitleLabel, 0, 1);
        contentLayout.Controls.Add(pageHeader, 0, 0);
        contentLayout.Controls.Add(pageHost, 0, 1);

        SelectPage(pageDefinitions[0]);

        statusStrip.Items.Add(statusLabel);
        statusStrip.Items.Add(new ToolStripSeparator());
        statusStrip.Items.Add(awsStatusLabel);
        statusStrip.Dock = DockStyle.Fill;
        statusStrip.Margin = Padding.Empty;
        statusStrip.SizingGrip = false;
        statusStrip.Padding = new Padding(12, 0, 12, 0);
        statusLabel.Spring = true;
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        statusLabel.Text = "Iniciando...";
        awsStatusLabel.Text = config.Provider switch
        {
            TtsProvider.Windows => "Motor: Windows local",
            TtsProvider.FishAudio => "Fish Audio: sin probar",
            TtsProvider.ElevenLabs => "ElevenLabs: sin probar",
            TtsProvider.TtsMonster => "TTS.Monster: sin probar",
            _ => "AWS: sin probar"
        };
        contentLayout.Controls.Add(statusStrip, 0, 2);

        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiColors.Background,
            Margin = Padding.Empty
        };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 216));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.Controls.Add(sidebar, 0, 0);
        shell.Controls.Add(contentLayout, 1, 0);
        Controls.Add(shell);
        UpdateTwitchConnectionButton();
        ApplyTheme();

        var applicationIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)
                             ?? SystemIcons.Application;
        Icon = applicationIcon;
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add(new ToolStripMenuItem($"TTS v{GetAppVersion()}") { Enabled = false });
        trayMenu.Items.Add(new ToolStripSeparator());
        var startupItem = new ToolStripMenuItem("Iniciar con Windows")
        {
            CheckOnClick = true,
            Checked = IsStartupEnabled()
        };
        startupItem.Click += (_, _) =>
        {
            var requestedState = startupItem.Checked;
            try
            {
                SetStartupEnabled(requestedState);
            }
            catch (Exception ex)
            {
                startupItem.Checked = !requestedState;
                MessageBox.Show(this, ex.Message, "No se pudo cambiar el inicio con Windows",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        trayMenu.Items.Add(startupItem);
        trayMenu.Items.Add("Abrir", null, (_, _) => ShowFromTray());
        trayMenu.Items.Add("Cerrar", null, (_, _) => Close());

        tray = new NotifyIcon
        {
            Text = $"TTS v{GetAppVersion()}",
            Visible = true,
            Icon = applicationIcon,
            ContextMenuStrip = trayMenu
        };
        tray.DoubleClick += (_, _) => ShowFromTray();

        refreshTimer.Interval = 1000;
        refreshTimer.Tick += RefreshStatus;
        refreshTimer.Start();

        Load += async (_, _) => await InitializeAsync();
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
                Hide();
        };
        FormClosing += async (_, _) =>
        {
            var lastWindowSize = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
            config.WindowWidth = lastWindowSize.Width;
            config.WindowHeight = lastWindowSize.Height;
            try
            {
                config.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "No se pudo guardar el tamaño de la ventana",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            cancellation.Cancel();
            refreshTimer.Stop();
            twitch.Stop();
            await channelPoints.StopAsync();
            await kick.StopAsync();
            tray.Visible = false;
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyWindowTheme();
    }

    private void ApplyWindowTheme()
    {
        if (IsHandleCreated)
            ApplyImmersiveTheme(Handle);
    }

    private static void ApplyImmersiveTheme(IntPtr handle)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
            return;

        var darkMode = useDarkTheme ? 1 : 0;
        if (DwmSetWindowAttribute(
                handle, DwmwaUseImmersiveDarkMode, ref darkMode, sizeof(int)) != 0)
            _ = DwmSetWindowAttribute(
                handle, DwmwaUseImmersiveDarkModeLegacy, ref darkMode, sizeof(int));

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            var captionColor = useDarkTheme
                ? ToDwmColor(UiColors.Background)
                : DwmColorDefault;
            var textColor = useDarkTheme
                ? ToDwmColor(UiColors.Text)
                : DwmColorDefault;
            _ = DwmSetWindowAttribute(
                handle, DwmwaCaptionColor, ref captionColor, sizeof(uint));
            _ = DwmSetWindowAttribute(
                handle, DwmwaTextColor, ref textColor, sizeof(uint));
        }

        _ = SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027);
    }

    private static uint ToDwmColor(Color color) =>
        (uint)(color.R | color.G << 8 | color.B << 16);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr window,
        int attribute,
        ref int value,
        int valueSize);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int DwmSetWindowAttribute(
        IntPtr window,
        int attribute,
        ref uint value,
        int valueSize);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    private Panel CreateConnectionsPage()
    {
        var page = CreatePage("Conexiones");
        var panel = CreateFormPanel(page);

        BeginCard(panel, "Twitch");
        ConfigureStatusLabel(twitchStatusLabel);
        AddControl(panel, twitchStatusLabel);
        AddHint(panel, "Leé el chat y los canjes de puntos de tu canal.");
        connectTwitchButton = CreatePrimaryButton("Conectar Twitch");
        connectTwitchButton.MinimumSize = new Size(170, 40);
        connectTwitchButton.Width = 170;
        connectTwitchButton.Click += async (_, _) => await ToggleTwitchConnectionAsync();
        AddControl(panel, connectTwitchButton);

        BeginCard(panel, "Kick");
        ConfigureStatusLabel(kickStatusLabel);
        AddControl(panel, kickStatusLabel);
        AddHint(panel, "Leé los mensajes del chat de Kick con el mismo comando.");
        connectKickButton = CreatePrimaryButton(
            string.IsNullOrWhiteSpace(secret.KickRelayToken) ? "Conectar Kick" : "Desconectar Kick");
        connectKickButton.MinimumSize = new Size(170, 40);
        connectKickButton.Width = 170;
        connectKickButton.Click += async (_, _) => await ToggleKickConnectionAsync();
        AddControl(panel, connectKickButton);
        UpdateKickConnectionButton();
        return page;
    }

    private static void ConfigureStatusLabel(Label label)
    {
        label.AutoSize = false;
        label.Dock = DockStyle.Top;
        label.Height = 26;
        label.Margin = new Padding(0, 0, 0, 4);
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.Tag = "status";
    }

    private Panel CreateTwitchPage()
    {
        var page = CreatePage("Twitch");
        var panel = CreateFormPanel(page);

        channel.Text = config.TwitchChannel;
        enableChannelPointsTts.Text = "Activar recompensa de puntos para TTS";
        enableChannelPointsTts.Checked = config.TwitchChannelPointsEnabled;
        rewardTitle.Text = config.TwitchTtsRewardTitle;
        rewardCost.Minimum = 1;
        rewardCost.Maximum = 1_000_000_000;
        rewardCost.Value = Math.Clamp(config.TwitchTtsRewardCost, 1, 1_000_000_000);
        rewardCooldownMode.DisplayMember = nameof(RewardCooldownOption.DisplayName);
        rewardCooldownMode.ValueMember = nameof(RewardCooldownOption.Value);
        rewardCooldownMode.DataSource = new[]
        {
            new RewardCooldownOption("Sin cooldown", AppConfig.RewardCooldownMode.None),
            new RewardCooldownOption("Una vez por usuario", AppConfig.RewardCooldownMode.PerUser),
            new RewardCooldownOption("Una vez para todos", AppConfig.RewardCooldownMode.Global)
        };
        SelectRewardCooldownMode(config.TwitchTtsRewardCooldownMode);
        rewardCooldownSeconds.Minimum = 1;
        rewardCooldownSeconds.Maximum = 3600;
        rewardCooldownSeconds.Value = Math.Clamp(config.TwitchTtsRewardCooldownSeconds, 1, 3600);
        rewardCooldownSeconds.Enabled =
            config.TwitchTtsRewardCooldownMode != AppConfig.RewardCooldownMode.None;
        rewardCooldownMode.SelectedValueChanged += (_, _) =>
            rewardCooldownSeconds.Enabled =
                GetRewardCooldownMode() != AppConfig.RewardCooldownMode.None;
        command.Text = config.Command;
        cooldown.Value = Math.Clamp(config.CooldownSeconds, 0, 3600);

        AddSectionHeading(panel, "Chat");
        AddField(panel, "Canal", channel);
        AddHint(panel, "Nombre del canal de Twitch cuyo chat se va a leer.");
        AddField(panel, "Comando", command);
        AddHint(panel, "Los espectadores escriben, por ejemplo: !tts hola. Solo se leen mensajes que empiezan con el comando.");

        cooldown.Minimum = 0;
        cooldown.Maximum = 3600;
        AddField(panel, "Cooldown por usuario (segundos)", cooldown);
        AddSectionHeading(panel, "Puntos del canal");
        AddField(panel, "Recompensa de puntos", enableChannelPointsTts);
        AddHint(panel, "Requiere ser dueño del canal, tener Channel Points y volver a vincular Twitch.");
        AddField(panel, "Título de la recompensa", rewardTitle);
        AddField(panel, "Costo en puntos", rewardCost);
        AddHint(panel, "Si la recompensa ya fue creada, el título y el costo se cambian desde Twitch.");
        AddField(panel, "Límite de canje", rewardCooldownMode);
        AddField(panel, "Intervalo (segundos)", rewardCooldownSeconds);
        AddHint(panel, "La app crea la recompensa y exige que el espectador escriba el texto.");
        AddHint(panel, "Por usuario: cancela y reembolsa intentos anticipados. Global: Twitch bloquea canjes durante el intervalo.");

        var rewardAlreadyCreated = !string.IsNullOrWhiteSpace(config.TwitchTtsRewardId);
        var save = CreatePrimaryButton("Guardar y reconectar");
        save.MinimumSize = new Size(200, 40);
        save.Width = 200;
        createTtsRewardButton = CreateButton(
            rewardAlreadyCreated ? "Recompensa creada" : "Crear recompensa TTS");
        createTtsRewardButton.MinimumSize = new Size(200, 40);
        createTtsRewardButton.Width = 200;
        rewardTitle.Enabled = !rewardAlreadyCreated;
        rewardCost.Enabled = !rewardAlreadyCreated;
        createTtsRewardButton.Enabled = !rewardAlreadyCreated;
        save.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(command.Text))
            {
                MessageBox.Show(this, "El comando no puede quedar vacío.",
                    "Configuración de Twitch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            config.TwitchChannel = channel.Text.Trim().TrimStart('#');
            config.TwitchChannelPointsEnabled = enableChannelPointsTts.Checked;
            config.TwitchTtsRewardTitle = rewardTitle.Text.Trim();
            config.TwitchTtsRewardCost = (int)rewardCost.Value;
            config.TwitchTtsRewardCooldownMode = GetRewardCooldownMode();
            config.TwitchTtsRewardCooldownSeconds = (int)rewardCooldownSeconds.Value;
            config.Command = command.Text.Trim();
            config.CooldownSeconds = (int)cooldown.Value;
            config.Save();
            try
            {
                if (config.TwitchChannelPointsEnabled &&
                    !string.IsNullOrWhiteSpace(config.TwitchTtsRewardId))
                    await channelPoints.UpdateRewardCooldownAsync(
                        config.TwitchTtsRewardId,
                        config.TwitchTtsRewardCooldownMode,
                        config.TwitchTtsRewardCooldownSeconds,
                        cancellation.Token);
                await twitch.ReconnectAsync(cancellation.Token);
                await channelPoints.ReconnectAsync(cancellation.Token);
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Twitch: no se pudo guardar la configuración";
                MessageBox.Show(this, ex.Message, "No se pudo guardar Twitch",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        createTtsRewardButton.Click += async (_, _) => await CreateTtsRewardAsync();
        page.Controls.Add(CreateActionBar(save, createTtsRewardButton));
        return page;
    }

    private Panel CreateAwsPage()
    {
        var page = CreatePage("Motor TTS");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = UiColors.Background
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));

        var providerSelector = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(PageMargin, 10, PageMargin, 0),
            BackColor = UiColors.Background
        };
        providerSelector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        providerSelector.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        providerSelector.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        var providerRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        providerRow.Controls.Add(new Label
        {
            Text = "Proveedor de voz",
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiColors.Text,
            Margin = new Padding(0, 11, 12, 0)
        });
        ttsProviderList.DropDownStyle = ComboBoxStyle.DropDownList;
        ttsProviderList.Width = 240;
        ttsProviderList.Height = 40;
        ttsProviderList.Margin = Padding.Empty;
        ttsProviderList.Items.AddRange(
            ["Amazon Polly", "Windows (local)", "Fish Audio", "ElevenLabs", "TTS.Monster"]);
        ttsProviderList.SelectedIndex = Math.Clamp((int)config.Provider, 0, 4);
        providerRow.Controls.Add(ttsProviderList);
        var fallbackSettings = CreateButton("Respaldo automático");
        fallbackSettings.MinimumSize = new Size(190, 40);
        fallbackSettings.Width = 190;
        fallbackSettings.Height = 40;
        fallbackSettings.Margin = new Padding(8, 0, 0, 0);
        fallbackSettings.Click += (_, _) => ConfigureFallbackSettings();
        providerRow.Controls.Add(fallbackSettings);
        providerSelector.Controls.Add(providerRow, 0, 0);
        fallbackSummary.Dock = DockStyle.Fill;
        fallbackSummary.TextAlign = ContentAlignment.MiddleLeft;
        fallbackSummary.ForeColor = UiColors.Muted;
        fallbackSummary.Margin = Padding.Empty;
        fallbackSummary.Tag = "hint";
        providerSelector.Controls.Add(fallbackSummary, 0, 1);
        UpdateFallbackSummary();
        var contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiColors.Background
        };
        layout.Controls.Add(providerSelector, 0, 0);
        layout.Controls.Add(contentHost, 0, 1);

        // Una sola barra de acciones, siempre visible, que actua sobre el proveedor elegido.
        var saveProvider = CreatePrimaryButton("Guardar");
        var testProvider = CreateButton("Probar voz");
        saveProvider.Click += (sender, args) =>
        {
            switch ((TtsProvider)ttsProviderList.SelectedIndex)
            {
                case TtsProvider.Windows:
                    SaveWindowsSettings();
                    break;
                case TtsProvider.FishAudio:
                    SaveFishAudioAsync(sender, args);
                    break;
                case TtsProvider.ElevenLabs:
                    SaveElevenLabsAsync(sender, args);
                    break;
                case TtsProvider.TtsMonster:
                    SaveTtsMonsterAsync(sender, args);
                    break;
                default:
                    SaveAwsAsync(sender, args);
                    break;
            }
        };
        testProvider.Click += async (_, _) =>
        {
            switch ((TtsProvider)ttsProviderList.SelectedIndex)
            {
                case TtsProvider.Windows:
                    await TestWindowsAsync();
                    break;
                case TtsProvider.FishAudio:
                    await TestFishAudioAsync();
                    break;
                case TtsProvider.ElevenLabs:
                    await TestElevenLabsAsync();
                    break;
                case TtsProvider.TtsMonster:
                    await TestTtsMonsterAsync();
                    break;
                default:
                    await TestAwsAsync();
                    break;
            }
        };
        var providerActionBar = CreateActionBar(saveProvider, testProvider);
        providerActionBar.Dock = DockStyle.Fill;
        layout.Controls.Add(providerActionBar, 0, 2);
        page.Controls.Add(layout);

        var panel = CreateFormPanel(contentHost);
        var windowsPanel = CreateFormPanel(contentHost);
        var fishAudioPanel = CreateFormPanel(contentHost);
        var elevenLabsPanel = CreateFormPanel(contentHost);
        var ttsMonsterPanel = CreateFormPanel(contentHost);
        var providerPanels = new[]
        {
            panel, windowsPanel, fishAudioPanel, elevenLabsPanel, ttsMonsterPanel
        };
        for (var index = 0; index < providerPanels.Length; index++)
            providerPanels[index].Visible = index == ttsProviderList.SelectedIndex;
        BeginCard(panel, "Cuenta de AWS");
        BeginCard(windowsPanel, "Voz de Windows");

        accessKey.Text = secret.AccessKeyId;
        secretKey.Text = secret.SecretAccessKey;
        accessKey.UseSystemPasswordChar = true;
        secretKey.UseSystemPasswordChar = true;

        AddField(panel, "Access key ID", accessKey);
        AddField(panel, "Secret access key", secretKey);
        AddHint(panel, "El uso de Amazon Polly puede generar cargos. Revisá los precios y beneficios vigentes de tu cuenta antes de usarlo.");
        var awsLinks = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        awsLinks.Controls.Add(CreateExternalLink(
            "Cuenta AWS",
            "https://signin.aws.amazon.com/signup?request_type=builderId"));
        awsLinks.Controls.Add(CreateExternalLink(
            "Precios de Polly",
            "https://aws.amazon.com/polly/pricing/"));
        awsLinks.Controls.Add(CreateExternalLink(
            "Plan gratuito",
            "https://aws.amazon.com/free/free-tier-faqs/"));
        AddControl(panel, awsLinks);
        revealAwsKeys.Text = "Mostrar claves";
        revealAwsKeys.Appearance = Appearance.Button;
        revealAwsKeys.AutoSize = false;
        revealAwsKeys.Size = new Size(160, 34);
        revealAwsKeys.FlatStyle = FlatStyle.Flat;
        revealAwsKeys.CheckedChanged += (_, _) =>
        {
            accessKey.UseSystemPasswordChar = !revealAwsKeys.Checked;
            secretKey.UseSystemPasswordChar = !revealAwsKeys.Checked;
            revealAwsKeys.Text = revealAwsKeys.Checked ? "Ocultar claves" : "Mostrar claves";
        };
        AddControl(panel, revealAwsKeys);

        regionList.DropDownStyle = ComboBoxStyle.DropDownList;
        regionList.DisplayMember = nameof(RegionOption.DisplayName);
        regionList.ValueMember = nameof(RegionOption.Id);
        regionList.DataSource = new List<RegionOption>
        {
            new("us-east-1", "EE. UU. Este — Virginia del Norte"),
            new("us-east-2", "EE. UU. Este — Ohio"),
            new("us-west-2", "EE. UU. Oeste — Oregón"),
            new("eu-west-1", "Europa — Irlanda"),
            new("eu-central-1", "Europa — Fráncfort"),
            new("eu-west-2", "Europa — Londres"),
            new("ap-southeast-1", "Asia Pacífico — Singapur"),
            new("ap-southeast-2", "Asia Pacífico — Sídney"),
            new("ap-northeast-1", "Asia Pacífico — Tokio")
        };
        regionList.SelectedValue = config.AwsRegion;
        if (regionList.SelectedIndex < 0)
            regionList.SelectedValue = "us-east-1";
        AddField(panel, "Región de AWS", regionList);
        AddHint(panel, "Usá la misma región donde habilitaste Polly en AWS.");

        BeginCard(panel, "Voz y motor");
        voiceList.DropDownStyle = ComboBoxStyle.DropDownList;
        voiceList.DisplayMember = nameof(PollyVoiceOption.DisplayName);
        voiceList.ValueMember = nameof(PollyVoiceOption.Id);
        voiceList.DataSource = new List<PollyVoiceOption>
        {
            new("Mia", "Mia", "Spanish (Mexican)", "es-MX", ["standard", "neural", "generative"]),
            new("Andres", "Andrés", "Spanish (US)", "es-US", ["standard", "neural", "generative"]),
            new("Lupe", "Lupe", "Spanish (US)", "es-US", ["standard", "neural", "generative"]),
            new("Lucia", "Lucía", "Spanish (Castilian)", "es-ES", ["standard", "neural"]),
            new("Sergio", "Sergio", "Spanish (Castilian)", "es-ES", ["standard", "neural"]),
            new("Conchita", "Conchita", "Spanish (Castilian)", "es-ES", ["standard"]),
            new("Enrique", "Enrique", "Spanish (Castilian)", "es-ES", ["standard"]),
            new("Penelope", "Penélope", "Spanish (US)", "es-US", ["standard"]),
            new("Miguel", "Miguel", "Spanish (US)", "es-US", ["standard"])
        };
        SelectVoice(config.VoiceId);
        AddField(panel, "Voz", voiceList);

        engineList.DropDownStyle = ComboBoxStyle.DropDownList;
        engineList.Items.AddRange(["standard", "neural", "generative", "long-form"]);
        engineList.Text = config.Engine;
        AddField(panel, "Motor", engineList);
        AddHint(panel, "Neural suena fluido; Generative puede ser más expresivo y costar más.");
        voiceList.SelectedIndexChanged += (_, _) => UpdateSupportedEngines();
        UpdateSupportedEngines();

        windowsVoiceList.DropDownStyle = ComboBoxStyle.DropDownList;
        AddField(windowsPanel, "Voz española instalada", windowsVoiceList);
        windowsVoiceStatus.Dock = DockStyle.Top;
        windowsVoiceStatus.Height = 42;
        windowsVoiceStatus.ForeColor = UiColors.Muted;
        windowsVoiceStatus.Tag = "hint";
        AddControl(windowsPanel, windowsVoiceStatus);
        AddHint(windowsPanel, "Usa las voces instaladas en Windows; no necesita cuenta ni clave de API.");

        BuildFishAudioPanel(fishAudioPanel);
        BuildElevenLabsPanel(elevenLabsPanel);
        BuildTtsMonsterPanel(ttsMonsterPanel);

        ttsProviderList.SelectedIndexChanged += async (_, _) =>
        {
            var selectedIndex = ttsProviderList.SelectedIndex;
            for (var index = 0; index < providerPanels.Length; index++)
                providerPanels[index].Visible = index == selectedIndex;
            providerPanels[selectedIndex].BringToFront();
            if (selectedIndex == (int)TtsProvider.Windows)
                LoadWindowsVoices();
            else
                await RefreshVoicesAsync();
        };
        if (ttsProviderList.SelectedIndex == (int)TtsProvider.Windows)
            LoadWindowsVoices();
        return page;
    }

    private void ConfigureFallbackSettings()
    {
        var dialog = new Form
        {
            Text = "Respaldo automático de TTS",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            ClientSize = new Size(560, 380),
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = UiColors.Background,
            ForeColor = UiColors.Text
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 4,
            BackColor = dialog.BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        dialog.Controls.Add(layout);

        var enabled = new CheckBox
        {
            Text = "Activar al agotarse la cuota del proveedor principal",
            Checked = config.TtsFallbackEnabled,
            AutoSize = true,
            ForeColor = dialog.ForeColor,
            BackColor = dialog.BackColor,
            Dock = DockStyle.Fill
        };
        layout.Controls.Add(enabled, 0, 0);

        layout.Controls.Add(new Label
        {
            Text = "Solo cambia si el proveedor principal agota su cuota. Los motores cloud pueden generar cargos; " +
                "configurá sus credenciales y voz antes de seleccionarlos.",
            Dock = DockStyle.Fill,
            ForeColor = UiColors.Muted,
            BackColor = dialog.BackColor,
            Tag = "hint"
        }, 0, 1);

        var providerLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = dialog.BackColor
        };
        providerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        providerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        var providerList = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            DisplayMember = nameof(FallbackProviderOption.Name),
            IntegralHeight = false,
            BackColor = UiColors.Input,
            ForeColor = dialog.ForeColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        var configuredProviders = (config.TtsFallbackProviders ?? [])
            .Distinct()
            .ToArray();
        var orderedProviders = configuredProviders
            .Concat(fallbackProviderOptions.Select(option => option.Provider))
            .Distinct();
        foreach (var provider in orderedProviders)
        {
            var option = fallbackProviderOptions.FirstOrDefault(
                item => item.Provider == provider);
            if (option is not null)
                providerList.Items.Add(option, configuredProviders.Contains(provider));
        }
        providerLayout.Controls.Add(providerList, 0, 0);

        var moveButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = dialog.BackColor
        };
        var moveUp = CreateButton("Subir");
        moveUp.MinimumSize = new Size(78, 36);
        moveUp.Size = new Size(78, 36);
        moveUp.Click += (_, _) => MoveFallbackProvider(providerList, -1);
        var moveDown = CreateButton("Bajar");
        moveDown.MinimumSize = new Size(78, 36);
        moveDown.Size = new Size(78, 36);
        moveDown.Click += (_, _) => MoveFallbackProvider(providerList, 1);
        moveButtons.Controls.Add(moveUp);
        moveButtons.Controls.Add(moveDown);
        providerLayout.Controls.Add(moveButtons, 1, 0);
        layout.Controls.Add(providerLayout, 0, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = dialog.BackColor
        };
        var save = CreatePrimaryButton("Guardar");
        save.MinimumSize = new Size(130, 36);
        save.Size = new Size(130, 36);
        save.Click += (_, _) =>
        {
            var providers = providerList.CheckedItems
                .OfType<FallbackProviderOption>()
                .Select(option => option.Provider)
                .ToList();
            if (enabled.Checked && providers.Count == 0)
            {
                MessageBox.Show(dialog,
                    "Seleccioná al menos un proveedor de respaldo o desactivá el cambio automático.",
                    "Respaldo automático", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                config.TtsFallbackEnabled = enabled.Checked;
                config.TtsFallbackProviders = providers;
                config.Save();
                dialog.DialogResult = DialogResult.OK;
                dialog.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(dialog, ex.Message, "No se pudo guardar el respaldo",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        var cancel = CreateButton("Cancelar");
        cancel.MinimumSize = new Size(130, 36);
        cancel.Size = new Size(130, 36);
        cancel.DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 0, 3);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        foreach (Control dialogControl in dialog.Controls)
            ThemeControlTree(dialogControl, UiColors.Background, UiColors.Surface,
                UiColors.Text, UiColors.Muted);
        dialog.HandleCreated += (_, _) => ApplyImmersiveTheme(dialog.Handle);

        if (dialog.ShowDialog(this) == DialogResult.OK)
            UpdateFallbackSummary();
        dialog.Dispose();
    }

    private static void MoveFallbackProvider(CheckedListBox providerList, int offset)
    {
        var selectedIndex = providerList.SelectedIndex;
        var targetIndex = selectedIndex + offset;
        if (selectedIndex < 0 || targetIndex < 0 || targetIndex >= providerList.Items.Count)
            return;

        var item = providerList.Items[selectedIndex];
        var isChecked = providerList.GetItemChecked(selectedIndex);
        providerList.Items.RemoveAt(selectedIndex);
        providerList.Items.Insert(targetIndex, item);
        providerList.SetItemChecked(targetIndex, isChecked);
        providerList.SelectedIndex = targetIndex;
    }

    private void UpdateFallbackSummary()
    {
        var providers = (config.TtsFallbackProviders ?? [])
            .Select(GetProviderName)
            .ToArray();
        fallbackSummary.Text = config.TtsFallbackEnabled && providers.Length > 0
            ? $"Respaldo: {string.Join(" → ", providers)}"
            : "Respaldo: desactivado";
    }

    private sealed record FallbackProviderOption(TtsProvider Provider, string Name);

    private void BuildFishAudioPanel(TableLayoutPanel panel)
    {
        BeginCard(panel, "Cuenta de Fish Audio");
        fishAudioApiKey.Text = secret.FishAudioApiKey;
        fishAudioApiKey.UseSystemPasswordChar = true;
        AddField(panel, "API key de Fish Audio", fishAudioApiKey);
        AddHint(panel, "S3 Pro Free no consume crédito de API, pero Fish no garantiza latencia ni disponibilidad; los demás modelos sí consumen crédito.");
        AddControl(panel, CreateProviderLinks(
            ("Crear API key", "https://fish.audio/app/developers/get-started/"),
            ("Precios y API", "https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits/")));

        BeginCard(panel, "Voz");
        fishAudioVoiceList.DropDownStyle = ComboBoxStyle.DropDownList;
        fishAudioVoiceList.DisplayMember = nameof(CloudTtsVoiceOption.DisplayName);
        fishAudioVoiceList.ValueMember = nameof(CloudTtsVoiceOption.Id);
        AddField(panel, "Voz española", fishAudioVoiceList);

        fishAudioModelList.DropDownStyle = ComboBoxStyle.DropDownList;
        fishAudioModelList.DisplayMember = nameof(CloudTtsModelOption.DisplayName);
        fishAudioModelList.ValueMember = nameof(CloudTtsModelOption.Id);
        fishAudioModelList.DataSource = new List<CloudTtsModelOption>
        {
            new("s3-pro-free", "S3 Pro Free — gratis"),
            new("s3-pro", "S3 Pro — pago"),
            new("s2.1-pro", "S2.1 Pro — pago"),
            new("s2-pro", "S2 Pro — pago"),
            new("drama-3", "Drama 3 — pago")
        };
        fishAudioModelList.SelectedValue = config.FishAudioModel;
        AddField(panel, "Modelo", fishAudioModelList);

        ConfigureDecimalInput(fishAudioSpeed, 0.5m, 2m, config.FishAudioSpeed, 0.1m);
        AddField(panel, "Velocidad (0,5–2)", fishAudioSpeed);
    }

    private void BuildElevenLabsPanel(TableLayoutPanel panel)
    {
        BeginCard(panel, "Cuenta de ElevenLabs");
        elevenLabsApiKey.Text = secret.ElevenLabsApiKey;
        elevenLabsApiKey.UseSystemPasswordChar = true;
        AddField(panel, "API key de ElevenLabs", elevenLabsApiKey);
        AddHint(panel, "El uso consume los créditos de tu plan.");
        AddControl(panel, CreateProviderLinks(
            ("Crear API key", "https://elevenlabs.io/app/settings/api-keys"),
            ("Planes y créditos", "https://elevenlabs.io/pricing")));

        BeginCard(panel, "Voz");
        elevenLabsVoiceList.DropDownStyle = ComboBoxStyle.DropDownList;
        elevenLabsVoiceList.DisplayMember = nameof(CloudTtsVoiceOption.DisplayName);
        elevenLabsVoiceList.ValueMember = nameof(CloudTtsVoiceOption.Id);
        AddField(panel, "Voz española", elevenLabsVoiceList);

        elevenLabsModelList.DropDownStyle = ComboBoxStyle.DropDownList;
        elevenLabsModelList.DisplayMember = nameof(CloudTtsModelOption.DisplayName);
        elevenLabsModelList.ValueMember = nameof(CloudTtsModelOption.Id);
        elevenLabsModelList.DataSource = new List<CloudTtsModelOption>
        {
            new(config.ElevenLabsModelId, config.ElevenLabsModelId)
        };
        AddField(panel, "Modelo", elevenLabsModelList);

        ConfigureDecimalInput(elevenLabsStability, 0m, 1m, config.ElevenLabsStability, 0.05m);
        ConfigureDecimalInput(elevenLabsSimilarity, 0m, 1m, config.ElevenLabsSimilarity, 0.05m);
        ConfigureDecimalInput(elevenLabsStyle, 0m, 1m, config.ElevenLabsStyle, 0.05m);
        ConfigureDecimalInput(elevenLabsSpeed, 0.7m, 1.2m, config.ElevenLabsSpeed, 0.05m);
        BeginCard(panel, "Ajustes de voz");
        AddField(panel, "Estabilidad", elevenLabsStability);
        AddField(panel, "Similitud", elevenLabsSimilarity);
        AddField(panel, "Exageración de estilo", elevenLabsStyle);
        AddField(panel, "Velocidad (0,7–1,2)", elevenLabsSpeed);
        elevenLabsSpeakerBoost.Text = "Refuerzo de similitud de voz";
        elevenLabsSpeakerBoost.Checked = config.ElevenLabsSpeakerBoost;
        elevenLabsSpeakerBoost.Dock = DockStyle.Top;
        elevenLabsSpeakerBoost.Height = 32;
        AddControl(panel, elevenLabsSpeakerBoost);
        AddHint(panel, "Menor estabilidad da más variación; el estilo puede aumentar el consumo.");
    }

    private void BuildTtsMonsterPanel(TableLayoutPanel panel)
    {
        BeginCard(panel, "Cuenta de TTS.Monster");
        ttsMonsterApiKey.Text = secret.TtsMonsterApiKey;
        ttsMonsterApiKey.UseSystemPasswordChar = true;
        AddField(panel, "API token de TTS.Monster", ttsMonsterApiKey);
        AddHint(panel, "Hasta 500 caracteres por mensaje. La síntesis usa el cupo de tu plan TTS.Monster.");
        AddControl(panel, CreateProviderLinks(
            ("Abrir TTS.Monster", "https://console.tts.monster"),
            ("Documentación de API", "https://docs.tts.monster")));

        BeginCard(panel, "Voz");
        ttsMonsterVoiceList.DropDownStyle = ComboBoxStyle.DropDownList;
        ttsMonsterVoiceList.DisplayMember = nameof(CloudTtsVoiceOption.DisplayName);
        ttsMonsterVoiceList.ValueMember = nameof(CloudTtsVoiceOption.Id);
        AddField(panel, "Voz española", ttsMonsterVoiceList);
    }

    private static void ConfigureDecimalInput(
        NumericInput control,
        decimal minimum,
        decimal maximum,
        decimal value,
        decimal increment)
    {
        control.Minimum = minimum;
        control.Maximum = maximum;
        control.DecimalPlaces = 2;
        control.Increment = increment;
        control.Value = Math.Clamp(value, minimum, maximum);
    }

    private FlowLayoutPanel CreateProviderLinks(params (string Text, string Url)[] links)
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        foreach (var (text, url) in links)
            panel.Controls.Add(CreateExternalLink(text, url));
        return panel;
    }

    private Panel CreateRulesPage()
    {
        var page = CreatePage("Reglas");
        var panel = CreateFormPanel(page);

        maxCharacters.Minimum = 1;
        maxCharacters.Maximum = 1000;
        maxCharacters.Value = Math.Clamp(config.MaxCharacters, 1, 1000);
        monthlyLimit.Minimum = 100;
        monthlyLimit.Maximum = 10000000;
        monthlyLimit.Value = Math.Clamp(config.CharacterLimitPerMonth, 100, 10000000);
        volume.Minimum = 0;
        volume.Maximum = 100;
        volume.Value = Math.Clamp(config.VolumePercent, 0, 100);

        blockedWords.Text = string.Join(", ", config.BlockedWords);
        blockedUsers.Text = string.Join(", ", config.BlockedUsers);
        ignoredBots.Text = string.Join(", ", config.IgnoredBots);

        AddSectionHeading(panel, "Límites");
        AddField(panel, "Largo máximo por mensaje", maxCharacters);
        AddField(panel, "Tope mensual de caracteres", monthlyLimit);
        AddHint(panel, "Este tope solo muestra avisos; no bloquea la síntesis.");
        AddField(panel, "Volumen", volume);
        AddSectionHeading(panel, "Filtros");
        AddField(panel, "Palabras prohibidas", blockedWords);
        AddHint(panel, "Separá las palabras con comas.");
        AddField(panel, "Usuarios bloqueados", blockedUsers);
        AddHint(panel, "Separá los nombres con comas.");
        AddField(panel, "Bots ignorados", ignoredBots);

        var save = CreatePrimaryButton("Guardar reglas");
        save.Click += (_, _) =>
        {
            config.MaxCharacters = (int)maxCharacters.Value;
            config.CharacterLimitPerMonth = (int)monthlyLimit.Value;
            config.VolumePercent = (int)volume.Value;
            config.BlockedWords = Split(blockedWords.Text);
            config.BlockedUsers = Split(blockedUsers.Text);
            config.IgnoredBots = Split(ignoredBots.Text);
            config.Save();
            statusLabel.Text = "Reglas guardadas";
        };
        page.Controls.Add(CreateActionBar(save));
        return page;
    }

    private Panel CreateAudioPage()
    {
        var page = CreatePage("Audio");
        var panel = CreateFormPanel(page);

        audioOutputList.DropDownStyle = ComboBoxStyle.DropDownList;
        audioOutputList.DisplayMember = nameof(AudioOutputDeviceOption.DisplayName);
        audioOutputList.ValueMember = nameof(AudioOutputDeviceOption.DeviceNumber);
        LoadAudioDevices();
        AddSectionHeading(panel, "Salida de voz");
        AddField(panel, "Dispositivo", audioOutputList);
        AddHint(panel, "Las pruebas usan esta salida. En Sonar, elegí el canal que captura OBS.");

        var refresh = CreateButton("Actualizar dispositivos");
        var save = CreatePrimaryButton("Guardar salida");
        refresh.Click += (_, _) => LoadAudioDevices();
        save.Click += (_, _) => SaveAudioDevice();
        page.Controls.Add(CreateActionBar(refresh, save));
        return page;
    }

    private void LoadAudioDevices()
    {
        var devices = AudioOutputDeviceService.Enumerate();
        audioOutputList.DataSource = null;
        audioOutputList.DisplayMember = nameof(AudioOutputDeviceOption.DisplayName);
        audioOutputList.ValueMember = nameof(AudioOutputDeviceOption.DeviceNumber);
        audioOutputList.DataSource = devices.ToList();

        var savedDevice = devices.FirstOrDefault(device =>
            device.DeviceNumber == config.AudioOutputDeviceNumber &&
            device.Name.Equals(config.AudioOutputDeviceName, StringComparison.OrdinalIgnoreCase));
        savedDevice ??= devices.FirstOrDefault(device =>
            device.Name.Equals(config.AudioOutputDeviceName, StringComparison.OrdinalIgnoreCase));
        audioOutputList.SelectedItem = savedDevice ?? devices[0];
    }

    private void SaveAudioDevice()
    {
        if (audioOutputList.SelectedItem is not AudioOutputDeviceOption selected)
            return;

        config.AudioOutputDeviceNumber = selected.DeviceNumber;
        config.AudioOutputDeviceName = selected.Name;
        try
        {
            AudioOutputDeviceService.ResolveDeviceNumber(config);
            config.Save();
            statusLabel.Text = $"Salida de audio: {selected.DisplayName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Salida de audio no disponible",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private Panel CreateQueuePage()
    {
        var page = CreatePage("Cola");
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(PageMargin, 8, PageMargin, 24),
            BackColor = UiColors.Background
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));

        simulationText.Text = "Hola, esta es una prueba";
        var simulateRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = UiColors.Background
        };
        simulateRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        simulateRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        simulateRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var simulationInput = new TextInputBox(simulationText)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 12, 4)
        };
        var simulate = CreatePrimaryButton("Simular mensaje");
        simulate.Dock = DockStyle.Fill;
        simulate.Margin = new Padding(0, 4, 0, 4);
        simulateRow.Controls.Add(simulationInput, 0, 0);
        simulateRow.Controls.Add(simulate, 1, 0);
        simulate.Click += async (_, _) =>
        {
            try
            {
                await queue.AddAsync("simulador", simulationText.Text, cancellation.Token);
                statusLabel.Text = "Mensaje de prueba agregado";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "No se pudo sintetizar",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        queueList.Dock = DockStyle.Fill;
        queueList.BackColor = UiColors.Input;
        queueList.BorderStyle = BorderStyle.None;
        queueList.DrawMode = DrawMode.OwnerDrawFixed;
        queueList.ItemHeight = 34;
        queueList.IntegralHeight = false;
        queueList.DrawItem += DrawQueueItem;

        queueEmptyLabel.Text = "La cola está vacía. Los mensajes del chat aparecen acá.";
        queueEmptyLabel.Dock = DockStyle.Fill;
        queueEmptyLabel.TextAlign = ContentAlignment.MiddleCenter;
        queueEmptyLabel.Tag = "hint";

        var queueHost = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 4),
            Padding = new Padding(1),
            BackColor = UiColors.Input,
            Tag = "inputSurface"
        };
        queueHost.Paint += (_, e) =>
        {
            using var border = new Pen(UiColors.Border);
            e.Graphics.DrawRectangle(border, 0, 0, queueHost.Width - 1, queueHost.Height - 1);
        };
        queueHost.Controls.Add(queueList);
        queueHost.Controls.Add(queueEmptyLabel);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 0),
            WrapContents = false,
            BackColor = UiColors.Background
        };
        var skip = CreateButton("Saltar");
        var pause = CreateButton("Pausar");
        var clear = CreateButton("Limpiar cola");
        skip.Click += (_, _) => queue.Skip();
        pause.Click += (_, _) => queue.TogglePause();
        clear.Click += (_, _) =>
        {
            queue.Clear();
            lock (cooldownNoticesLock)
                cooldownNotices.Clear();
            RefreshQueue();
        };
        buttons.Controls.Add(skip);
        buttons.Controls.Add(pause);
        buttons.Controls.Add(clear);

        panel.Controls.Add(simulateRow, 0, 0);
        panel.Controls.Add(queueHost, 0, 1);
        panel.Controls.Add(buttons, 0, 2);
        LimitContentWidth(panel, 960);
        page.Controls.Add(panel);
        return page;
    }

    private void DrawQueueItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || sender is not ListBox list)
            return;

        var text = list.Items[e.Index]?.ToString() ?? "";
        var playing = text.StartsWith("Reproduciendo:", StringComparison.Ordinal);
        var ignored = text.StartsWith("Ignorado", StringComparison.Ordinal);
        using var background = new SolidBrush(
            playing ? UiColors.SelectedNavigation : UiColors.Input);
        e.Graphics.FillRectangle(background, e.Bounds);
        TextRenderer.DrawText(
            e.Graphics,
            text,
            list.Font,
            new Rectangle(e.Bounds.X + 12, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 24), e.Bounds.Height),
            playing ? UiColors.Accent : ignored ? UiColors.Muted : UiColors.Text,
            TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPrefix);
        using var line = new Pen(UiColors.Border);
        e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
    }

    private async Task InitializeAsync()
    {
        SelectRewardCooldownMode(config.TwitchTtsRewardCooldownMode);
        rewardCooldownSeconds.Value =
            Math.Clamp(config.TwitchTtsRewardCooldownSeconds, 1, 3600);
        rewardCooldownSeconds.Enabled =
            config.TwitchTtsRewardCooldownMode != AppConfig.RewardCooldownMode.None;
        LoadAudioDevices();
        try
        {
            await server.StartAsync(cancellation.Token);
        }
        catch (Exception ex) when (IsAddressAlreadyInUse(ex))
        {
            statusLabel.Text = $"Servidor local: puerto {config.Port} ocupado";
            MessageBox.Show(
                this,
                $"No se pudo iniciar el servidor local porque el puerto {config.Port} ya está ocupado. " +
                "Cerrá la otra instancia o aplicación que lo esté usando y volvé a abrir TTS.\n\n" +
                "El resto de la app seguirá funcionando, pero el panel local y la salida para OBS " +
                "no estarán disponibles.",
                "Puerto local ocupado",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        await twitch.ReconnectAsync(cancellation.Token);
        await channelPoints.ReconnectAsync(cancellation.Token);
        await kick.StartAsync(cancellation.Token);
        await RefreshRewardCooldownAsync();
        await RefreshVoicesAsync();
    }

    private static bool IsAddressAlreadyInUse(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SocketException
                {
                    SocketErrorCode: SocketError.AddressAlreadyInUse
                })
                return true;
        }

        return false;
    }

    private async Task ConnectKickAsync()
    {
        if (connectKickButton is null)
            return;

        connectKickButton.Enabled = false;
        try
        {
            await kick.ConnectAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Kick: no se pudo conectar";
            MessageBox.Show(this, ex.Message, "No se pudo conectar Kick",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            connectKickButton.Enabled = true;
            UpdateKickConnectionButton();
        }
    }

    private void UpdateKickConnectionButton()
    {
        var linked = !string.IsNullOrWhiteSpace(secret.KickRelayToken);
        if (connectKickButton is not null)
            connectKickButton.Text = linked ? "Desconectar Kick" : "Conectar Kick";
        var name = string.IsNullOrWhiteSpace(secret.KickRelayUsername)
            ? ""
            : $" como {secret.KickRelayUsername}";
        kickStatusLabel.Text = linked ? $"Cuenta vinculada{name}" : "Sin vincular";
        kickStatusLabel.ForeColor = linked ? UiColors.Success : UiColors.Muted;
    }

    private async Task ToggleKickConnectionAsync()
    {
        if (string.IsNullOrWhiteSpace(secret.KickRelayToken))
            await ConnectKickAsync();
        else
            await DisconnectKickAsync();
    }

    private async Task DisconnectKickAsync()
    {
        if (connectKickButton is null)
            return;

        connectKickButton.Enabled = false;
        try
        {
            await kick.DisconnectAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Kick: no se pudo desconectar";
            MessageBox.Show(this, ex.Message, "No se pudo desconectar Kick",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            connectKickButton.Enabled = true;
            UpdateKickConnectionButton();
        }
    }

    private bool IsTwitchLinked =>
        twitchConnected ||
        !string.IsNullOrWhiteSpace(secret.TwitchAccessToken) ||
        !string.IsNullOrWhiteSpace(secret.TwitchRefreshToken);

    private async Task ToggleTwitchConnectionAsync()
    {
        if (IsTwitchLinked)
            await DisconnectTwitchAsync();
        else
            await ConnectTwitchAsync();
    }

    private async Task DisconnectTwitchAsync()
    {
        if (connectTwitchButton is null)
            return;

        twitchDisconnecting = true;
        UpdateTwitchConnectionButton();
        try
        {
            await channelPoints.StopAsync();
            twitch.Stop();
            twitchConnected = false;
            secret.TwitchAccessToken = "";
            secret.TwitchRefreshToken = "";
            secret.TwitchUsername = "";
            try
            {
                SecretProtector.Save(secret);
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Twitch: desconectado; no se guardó el cierre de sesión";
                MessageBox.Show(
                    this,
                    $"La conexión se cerró, pero no se pudieron borrar las credenciales locales. " +
                    $"Es posible que Twitch vuelva a conectarse al abrir la app.\n\n{ex.Message}",
                    "No se pudo guardar la desconexión",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            statusLabel.Text = "Twitch: desconectado";
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Twitch: no se pudo desconectar";
            MessageBox.Show(this, ex.Message, "No se pudo desconectar Twitch",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            twitchDisconnecting = false;
            UpdateTwitchConnectionButton();
        }
    }

    private async Task ConnectTwitchAsync()
    {
        if (connectTwitchButton is null)
            return;
        if (string.IsNullOrWhiteSpace(command.Text))
        {
            MessageBox.Show(this, "El comando no puede quedar vacío.",
                "Configuración de Twitch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        twitchConnecting = true;
        UpdateTwitchConnectionButton();
        try
        {
            config.TwitchChannel = channel.Text.Trim().TrimStart('#');
            config.TwitchChannelPointsEnabled = enableChannelPointsTts.Checked;
            config.TwitchTtsRewardTitle = rewardTitle.Text.Trim();
            config.TwitchTtsRewardCost = (int)rewardCost.Value;
            config.TwitchTtsRewardCooldownMode = GetRewardCooldownMode();
            config.TwitchTtsRewardCooldownSeconds = (int)rewardCooldownSeconds.Value;
            config.Command = command.Text.Trim();
            config.CooldownSeconds = (int)cooldown.Value;
            config.Save();

            var device = await oauth.BeginDeviceLoginAsync(cancellation.Token);
            Process.Start(new ProcessStartInfo(device.VerificationUri) { UseShellExecute = true });
            var choice = MessageBox.Show(
                this,
                $"Se abrió Twitch en el navegador.\n\nIngresá este código si te lo solicita:\n\n{device.UserCode}\n\nAutorizá el acceso y presioná Aceptar para terminar la conexión.",
                "Vincular cuenta Twitch",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information);
            if (choice != DialogResult.OK)
                return;

            var username = await oauth.CompleteDeviceLoginAsync(device, cancellation.Token);
            await twitch.ReconnectAsync(cancellation.Token);
            await RefreshRewardCooldownAsync();
            await channelPoints.ReconnectAsync(cancellation.Token);
            MessageBox.Show(this, $"La cuenta @{username} quedó conectada a Twitch.",
                "Twitch conectado", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Twitch: no se pudo vincular";
            MessageBox.Show(this, ex.Message, "No se pudo conectar Twitch",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            twitchConnecting = false;
            UpdateTwitchConnectionButton();
        }
    }

    private void UpdateTwitchConnectionButton()
    {
        if (connectTwitchButton is null)
            return;

        var isLinked = IsTwitchLinked;
        connectTwitchButton.Text = twitchConnecting
            ? "Conectando Twitch..."
            : twitchDisconnecting
                ? "Desconectando Twitch..."
                : isLinked
                    ? "Desconectar Twitch"
                    : "Conectar Twitch";
        connectTwitchButton.Enabled = !twitchConnecting && !twitchDisconnecting;
        var isConnected = twitchConnected;
        var isPrimary = !isLinked || isConnected;
        connectTwitchButton.Tag = isConnected
            ? "connected"
            : isLinked ? "secondary" : "primary";
        connectTwitchButton.BackColor = isPrimary ? UiColors.Accent : UiColors.RaisedSurface;
        connectTwitchButton.ForeColor = isPrimary ? UiColors.PrimaryText : UiColors.Text;
        connectTwitchButton.FlatAppearance.BorderSize = isPrimary ? 0 : 1;
        connectTwitchButton.FlatAppearance.BorderColor =
            isPrimary ? UiColors.Accent : UiColors.Border;
        connectTwitchButton.FlatAppearance.MouseOverBackColor =
            isPrimary ? UiColors.AccentHover : UiColors.SelectedNavigation;
        connectTwitchButton.FlatAppearance.MouseDownBackColor =
            isPrimary ? UiColors.AccentHover : UiColors.SelectedNavigation;

        var twitchUser = string.IsNullOrWhiteSpace(secret.TwitchUsername)
            ? ""
            : $" como @{secret.TwitchUsername}";
        if (twitchConnecting)
        {
            twitchStatusLabel.Text = "Conectando…";
            twitchStatusLabel.ForeColor = UiColors.Muted;
        }
        else if (twitchDisconnecting)
        {
            twitchStatusLabel.Text = "Desconectando…";
            twitchStatusLabel.ForeColor = UiColors.Muted;
        }
        else if (isConnected)
        {
            twitchStatusLabel.Text = $"Conectado a #{config.TwitchChannel}{twitchUser}";
            twitchStatusLabel.ForeColor = UiColors.Success;
        }
        else if (isLinked)
        {
            twitchStatusLabel.Text = $"Cuenta vinculada{twitchUser}; sin conexión al chat";
            twitchStatusLabel.ForeColor = UiColors.Warning;
        }
        else
        {
            twitchStatusLabel.Text = "Sin vincular";
            twitchStatusLabel.ForeColor = UiColors.Muted;
        }
    }

    private async Task CreateTtsRewardAsync()
    {
        if (!string.IsNullOrWhiteSpace(config.TwitchTtsRewardId))
        {
            MessageBox.Show(this, "La recompensa TTS ya está configurada.",
                "Recompensa TTS", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!enableChannelPointsTts.Checked)
        {
            MessageBox.Show(this, "Activá primero la recompensa de puntos para TTS.",
                "Recompensa TTS", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            config.TwitchChannel = channel.Text.Trim().TrimStart('#');
            config.TwitchTtsRewardTitle = rewardTitle.Text.Trim();
            config.TwitchTtsRewardCost = (int)rewardCost.Value;
            config.TwitchTtsRewardCooldownMode = GetRewardCooldownMode();
            config.TwitchTtsRewardCooldownSeconds = (int)rewardCooldownSeconds.Value;
            config.TwitchChannelPointsEnabled = true;
            config.Save();

            var reward = await channelPoints.CreateTtsRewardAsync(
                config.TwitchTtsRewardTitle,
                config.TwitchTtsRewardCost,
                config.TwitchTtsRewardCooldownMode,
                config.TwitchTtsRewardCooldownSeconds,
                cancellation.Token);
            config.TwitchTtsRewardId = reward.Id;
            config.TwitchTtsRewardTitle = reward.Title;
            config.TwitchTtsRewardCost = reward.Cost;
            config.Save();
            rewardTitle.Enabled = false;
            rewardCost.Enabled = false;
            if (createTtsRewardButton is not null)
            {
                createTtsRewardButton.Enabled = false;
                createTtsRewardButton.Text = "Recompensa creada";
            }
            await channelPoints.ReconnectAsync(cancellation.Token);
            MessageBox.Show(this,
                $"La recompensa \"{reward.Title}\" quedó configurada por {reward.Cost} puntos y ya pide texto al espectador.",
                "Recompensa TTS lista", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Twitch: no se pudo crear la recompensa";
            MessageBox.Show(this, ex.Message, "No se pudo crear la recompensa TTS",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task RefreshRewardCooldownAsync()
    {
        if (!config.TwitchChannelPointsEnabled ||
            string.IsNullOrWhiteSpace(config.TwitchTtsRewardId))
            return;

        try
        {
            var actualCooldown = await channelPoints.GetTtsRewardCooldownAsync(
                config.TwitchTtsRewardId, cancellation.Token);
            var mode = config.TwitchTtsRewardCooldownMode;
            var seconds = config.TwitchTtsRewardCooldownSeconds;

            if (actualCooldown.IsGlobalEnabled)
            {
                if (actualCooldown.GlobalCooldownSeconds is < 1 or > 3600)
                    throw new InvalidOperationException(
                        $"Twitch tiene un cooldown global de {actualCooldown.GlobalCooldownSeconds} segundos, fuera del rango que esta versión puede editar (1–3600).");
                mode = AppConfig.RewardCooldownMode.Global;
                seconds = actualCooldown.GlobalCooldownSeconds;
            }

            config.TwitchTtsRewardCooldownMode = mode;
            config.TwitchTtsRewardCooldownSeconds = seconds;
            SelectRewardCooldownMode(mode);
            rewardCooldownSeconds.Value = Math.Clamp(seconds, 1, 3600);
            rewardCooldownSeconds.Enabled = mode != AppConfig.RewardCooldownMode.None;
            if (!actualCooldown.IsGlobalEnabled &&
                mode == AppConfig.RewardCooldownMode.Global)
                statusLabel.Text = "Cooldown global guardado en la app; Twitch informa que no está aplicado. Tocá Guardar y reconectar para sincronizarlo.";
            config.Save();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            statusLabel.Text = $"Twitch: no se pudo consultar el cooldown de la recompensa ({ex.Message})";
        }
    }

    private async void SaveAwsAsync(object? sender, EventArgs e)
    {
        SaveAwsValues();
        statusLabel.Text = "Credenciales y voz guardadas";
        awsStatusLabel.Text = "AWS: configuración guardada";
        await RefreshVoicesAsync();
    }

    private async Task TestAwsAsync()
    {
        try
        {
            SaveAwsValues();
            await queue.AddAsync(
                "Prueba de voz",
                "Hola, esta es una prueba de la voz seleccionada.",
                cancellation.Token,
                forceLocalPlayback: true);
            awsStatusLabel.Text = "AWS: muestra en la cola";
            MessageBox.Show(this,
                "Amazon Polly generó la muestra y la agregó a la reproducción local. La vas a escuchar cuando llegue su turno en la cola.",
                "Prueba de voz", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            awsStatusLabel.Text = "AWS: error";
            MessageBox.Show(this, ex.Message, "No se pudo probar Polly",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task RefreshVoicesAsync()
    {
        var selectedProvider = (TtsProvider)ttsProviderList.SelectedIndex;
        if (selectedProvider == TtsProvider.Windows)
        {
            LoadWindowsVoices();
            return;
        }
        if (selectedProvider is TtsProvider.FishAudio or TtsProvider.ElevenLabs or TtsProvider.TtsMonster)
        {
            await RefreshCloudProviderOptionsAsync(selectedProvider);
            return;
        }
        if (string.IsNullOrWhiteSpace(secret.AccessKeyId) ||
            string.IsNullOrWhiteSpace(secret.SecretAccessKey))
            return;
        try
        {
            var selectedVoice = config.VoiceId;
            var selectedEngine = config.Engine;
            var voices = await engine.GetSpanishVoicesAsync(cancellation.Token);
            if (!voices.Any(voice =>
                    voice.Id.Equals(selectedVoice, StringComparison.OrdinalIgnoreCase)))
            {
                awsStatusLabel.Text = $"AWS: se conserva la voz guardada ({selectedVoice}); no apareció en la lista de esta región";
                return;
            }
            voiceList.BeginUpdate();
            voiceList.DataSource = null;
            voiceList.DisplayMember = nameof(PollyVoiceOption.DisplayName);
            voiceList.ValueMember = nameof(PollyVoiceOption.Id);
            voiceList.DataSource = voices.ToList();
            voiceList.EndUpdate();
            SelectVoice(selectedVoice);
            UpdateSupportedEngines(selectedEngine);
        }
        catch (Exception ex)
        {
            awsStatusLabel.Text = "AWS: error al listar voces";
            statusLabel.Text = $"No se pudo cargar la lista de voces: {ex.Message}";
        }
    }

    private void SaveAwsValues()
    {
        config.Provider = TtsProvider.AmazonPolly;
        secret.AccessKeyId = accessKey.Text.Trim();
        secret.SecretAccessKey = secretKey.Text.Trim();
        config.AwsRegion = regionList.SelectedValue?.ToString() ?? "us-east-1";
        config.VoiceId = voiceList.SelectedValue?.ToString() ?? "Mia";
        config.Engine = engineList.Text.Trim();
        SecretProtector.Save(secret);
        config.Save();
    }

    private async Task RefreshCloudProviderOptionsAsync(TtsProvider provider)
    {
        var providerName = GetProviderName(provider);
        if (string.IsNullOrWhiteSpace(GetProviderApiKey(provider)))
        {
            awsStatusLabel.Text = $"{providerName}: ingresá la API key";
            return;
        }

        try
        {
            var voicesTask = engine.GetCloudVoicesAsync(provider, cancellation.Token);
            var modelsTask = provider == TtsProvider.TtsMonster
                ? Task.FromResult<IReadOnlyList<CloudTtsModelOption>>([])
                : engine.GetCloudModelsAsync(provider, cancellation.Token);
            await Task.WhenAll(voicesTask, modelsTask);
            var voices = await voicesTask;
            var models = await modelsTask;
            var selectedVoice = GetConfiguredCloudVoice(provider);

            var voiceList = GetCloudVoiceList(provider);
            BindCloudVoices(voiceList, voices, selectedVoice);
            var displayedVoice = voiceList.SelectedValue?.ToString() ?? "";
            if (selectedVoice.Length > 0 &&
                !selectedVoice.Equals(displayedVoice, StringComparison.Ordinal))
            {
                SetConfiguredCloudVoice(provider, displayedVoice);
                config.Save();
                statusLabel.Text = displayedVoice.Length > 0
                    ? $"{providerName}: se reemplazó la voz anterior porque su idioma no está confirmado como español."
                    : $"{providerName}: la voz anterior no está confirmada como español; elegí otra antes de sintetizar.";
            }
            if (provider != TtsProvider.TtsMonster)
            {
                var selectedModel = GetConfiguredCloudModel(provider);
                var modelList = GetCloudModelList(provider);
                BindCloudModels(modelList, models, selectedModel);
            }
            awsStatusLabel.Text = voices.Count > 0
                ? $"{providerName}: voces cargadas"
                : $"{providerName}: no se encontraron voces identificadas en español";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            awsStatusLabel.Text = $"{providerName}: error al cargar opciones";
            statusLabel.Text = $"{providerName}: no se pudieron cargar voces o modelos ({ex.Message})";
        }
    }

    private string GetProviderApiKey(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => secret.FishAudioApiKey,
            TtsProvider.ElevenLabs => secret.ElevenLabsApiKey,
            TtsProvider.TtsMonster => secret.TtsMonsterApiKey,
            _ => ""
        };

    private static string GetProviderName(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => "Fish Audio",
            TtsProvider.ElevenLabs => "ElevenLabs",
            TtsProvider.TtsMonster => "TTS.Monster",
            _ => "Proveedor"
        };

    private string GetConfiguredCloudVoice(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => config.FishAudioVoiceId,
            TtsProvider.ElevenLabs => config.ElevenLabsVoiceId,
            TtsProvider.TtsMonster => config.TtsMonsterVoiceId,
            _ => ""
        };

    private void SetConfiguredCloudVoice(TtsProvider provider, string voiceId)
    {
        switch (provider)
        {
            case TtsProvider.FishAudio:
                config.FishAudioVoiceId = voiceId;
                break;
            case TtsProvider.ElevenLabs:
                config.ElevenLabsVoiceId = voiceId;
                break;
            case TtsProvider.TtsMonster:
                config.TtsMonsterVoiceId = voiceId;
                break;
        }
    }

    private string GetConfiguredCloudModel(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => config.FishAudioModel,
            TtsProvider.ElevenLabs => config.ElevenLabsModelId,
            _ => ""
        };

    private ThemedComboBox GetCloudVoiceList(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => fishAudioVoiceList,
            TtsProvider.ElevenLabs => elevenLabsVoiceList,
            TtsProvider.TtsMonster => ttsMonsterVoiceList,
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };

    private ThemedComboBox GetCloudModelList(TtsProvider provider) =>
        provider switch
        {
            TtsProvider.FishAudio => fishAudioModelList,
            TtsProvider.ElevenLabs => elevenLabsModelList,
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };

    private static void BindCloudVoices(
        ThemedComboBox list,
        IReadOnlyList<CloudTtsVoiceOption> voices,
        string selectedId)
    {
        list.BeginUpdate();
        try
        {
            list.DataSource = null;
            list.DisplayMember = nameof(CloudTtsVoiceOption.DisplayName);
            list.ValueMember = nameof(CloudTtsVoiceOption.Id);
            list.DataSource = voices.ToList();
            list.SelectedValue = selectedId;
            if (list.SelectedIndex < 0 && voices.Count > 0)
                list.SelectedIndex = 0;
        }
        finally
        {
            list.EndUpdate();
        }
    }

    private static void BindCloudModels(
        ThemedComboBox list,
        IReadOnlyList<CloudTtsModelOption> models,
        string selectedId)
    {
        list.BeginUpdate();
        try
        {
            list.DataSource = null;
            list.DisplayMember = nameof(CloudTtsModelOption.DisplayName);
            list.ValueMember = nameof(CloudTtsModelOption.Id);
            list.DataSource = models.ToList();
            list.SelectedValue = selectedId;
            if (list.SelectedIndex < 0 && models.Count > 0)
                list.SelectedIndex = 0;
        }
        finally
        {
            list.EndUpdate();
        }
    }

    private async void SaveFishAudioAsync(object? sender, EventArgs e)
    {
        try
        {
            SaveFishAudioValues();
            statusLabel.Text = "Fish Audio guardado";
            await RefreshCloudProviderOptionsAsync(TtsProvider.FishAudio);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "No se pudo guardar Fish Audio",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveFishAudioValues()
    {
        config.Provider = TtsProvider.FishAudio;
        secret.FishAudioApiKey = fishAudioApiKey.Text.Trim();
        config.FishAudioVoiceId =
            fishAudioVoiceList.SelectedValue?.ToString() ?? config.FishAudioVoiceId;
        config.FishAudioModel =
            fishAudioModelList.SelectedValue?.ToString() ?? config.FishAudioModel;
        config.FishAudioSpeed = fishAudioSpeed.Value;
        SecretProtector.Save(secret);
        config.Save();
    }

    private async void SaveElevenLabsAsync(object? sender, EventArgs e)
    {
        try
        {
            SaveElevenLabsValues();
            statusLabel.Text = "ElevenLabs guardado";
            await RefreshCloudProviderOptionsAsync(TtsProvider.ElevenLabs);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "No se pudo guardar ElevenLabs",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveElevenLabsValues()
    {
        config.Provider = TtsProvider.ElevenLabs;
        secret.ElevenLabsApiKey = elevenLabsApiKey.Text.Trim();
        config.ElevenLabsVoiceId =
            elevenLabsVoiceList.SelectedValue?.ToString() ?? config.ElevenLabsVoiceId;
        config.ElevenLabsModelId =
            elevenLabsModelList.SelectedValue?.ToString() ?? config.ElevenLabsModelId;
        config.ElevenLabsStability = elevenLabsStability.Value;
        config.ElevenLabsSimilarity = elevenLabsSimilarity.Value;
        config.ElevenLabsStyle = elevenLabsStyle.Value;
        config.ElevenLabsSpeed = elevenLabsSpeed.Value;
        config.ElevenLabsSpeakerBoost = elevenLabsSpeakerBoost.Checked;
        SecretProtector.Save(secret);
        config.Save();
    }

    private async void SaveTtsMonsterAsync(object? sender, EventArgs e)
    {
        try
        {
            SaveTtsMonsterValues();
            statusLabel.Text = "TTS.Monster guardado";
            await RefreshCloudProviderOptionsAsync(TtsProvider.TtsMonster);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "No se pudo guardar TTS.Monster",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveTtsMonsterValues()
    {
        config.Provider = TtsProvider.TtsMonster;
        secret.TtsMonsterApiKey = ttsMonsterApiKey.Text.Trim();
        config.TtsMonsterVoiceId =
            ttsMonsterVoiceList.SelectedValue?.ToString() ?? config.TtsMonsterVoiceId;
        SecretProtector.Save(secret);
        config.Save();
    }

    private Task TestFishAudioAsync() =>
        TestCloudProviderAsync(SaveFishAudioValues, "Fish Audio");

    private Task TestElevenLabsAsync() =>
        TestCloudProviderAsync(SaveElevenLabsValues, "ElevenLabs");

    private Task TestTtsMonsterAsync() =>
        TestCloudProviderAsync(SaveTtsMonsterValues, "TTS.Monster");

    private async Task TestCloudProviderAsync(Action saveSettings, string provider)
    {
        try
        {
            saveSettings();
            await queue.AddAsync(
                $"Prueba de voz {provider}",
                "Hola, esta es una prueba de voz.",
                cancellation.Token,
                forceLocalPlayback: true);
            awsStatusLabel.Text = $"{provider}: muestra en la cola";
            MessageBox.Show(this,
                $"{provider} generó la muestra y la agregó a la reproducción local. La vas a escuchar cuando llegue su turno en la cola.",
                "Prueba de voz", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            awsStatusLabel.Text = $"{provider}: error en la prueba";
            MessageBox.Show(this, ex.Message, $"No se pudo probar {provider}",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void LoadWindowsVoices()
    {
        try
        {
            windowsVoiceList.Items.Clear();
            var voices = engine.GetSpanishWindowsVoices();
            var selectedVoice = config.WindowsVoiceName;
            windowsVoiceList.BeginUpdate();
            windowsVoiceList.Items.Clear();
            windowsVoiceList.Items.AddRange(voices.Cast<object>().ToArray());
            windowsVoiceList.SelectedItem = voices.FirstOrDefault(voice =>
                voice.Equals(selectedVoice, StringComparison.OrdinalIgnoreCase));
            if (windowsVoiceList.SelectedIndex < 0 && voices.Count > 0)
                windowsVoiceList.SelectedIndex = 0;
            windowsVoiceList.EndUpdate();
            windowsVoiceStatus.Text = voices.Count == 0
                ? "No hay voces españolas instaladas. Agregá una voz en español desde la configuración de idioma y voz de Windows y volvé a abrir la app."
                : $"{voices.Count} voces españolas disponibles. El uso local se registra para estadísticas, pero no genera cargos.";
        }
        catch (Exception ex)
        {
            windowsVoiceStatus.Text = $"No se pudieron leer las voces de Windows: {ex.Message}";
        }
    }

    private bool SaveWindowsSettings()
    {
        if (windowsVoiceList.SelectedItem is not string voiceName)
        {
            MessageBox.Show(this, "Instalá o seleccioná una voz española de Windows.",
                "Voz local", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        config.Provider = TtsProvider.Windows;
        config.WindowsVoiceName = voiceName;
        config.Save();
        statusLabel.Text = "Motor local de Windows guardado";
        awsStatusLabel.Text = "Motor: Windows local";
        return true;
    }

    private LinkLabel CreateExternalLink(string text, string url)
    {
        var link = new LinkLabel
        {
            Text = text,
            AutoSize = true,
            LinkColor = UiColors.Accent,
            ActiveLinkColor = UiColors.AccentHover,
            VisitedLinkColor = UiColors.Accent,
            Margin = new Padding(0, 7, 18, 0)
        };
        link.LinkClicked += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "No se pudo abrir el enlace",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        return link;
    }

    private async Task TestWindowsAsync()
    {
        try
        {
            if (!SaveWindowsSettings())
                return;
            await queue.AddAsync(
                "Prueba de voz local",
                "Hola, esta es una prueba de la voz local de Windows.",
                cancellation.Token,
                forceLocalPlayback: true);
            awsStatusLabel.Text = "Motor: muestra local en la cola";
            MessageBox.Show(this,
                "Windows generó la muestra y la agregó a la reproducción local. La vas a escuchar cuando llegue su turno en la cola.",
                "Prueba de voz", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            awsStatusLabel.Text = "Motor: error en la prueba local";
            MessageBox.Show(this, ex.Message, "No se pudo probar la voz local",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void RefreshStatus(object? sender, EventArgs e)
    {
        RefreshQueue();
        if (pages.Any(item => item.Page.Tag?.ToString() == "Consumo" && item.Page.Visible))
            RefreshUsageGrid();
    }

    private void RefreshQueue()
    {
        queueList.BeginUpdate();
        queueList.Items.Clear();
        if (queue.Current is not null)
            queueList.Items.Add($"Reproduciendo: {queue.Current.User}: {queue.Current.Text}");
        foreach (var item in queue.Items)
            queueList.Items.Add($"En espera: {item.User}: {item.Text}");
        string[] ignoredMessages;
        lock (cooldownNoticesLock)
            ignoredMessages = cooldownNotices.ToArray();
        foreach (var notice in ignoredMessages)
            queueList.Items.Add(notice);
        queueList.EndUpdate();
        var queueIsEmpty = queueList.Items.Count == 0;
        queueList.Visible = !queueIsEmpty;
        queueEmptyLabel.Visible = queueIsEmpty;
        if (queue.Current is not null)
            statusLabel.Text = $"Reproduciendo: {queue.Current.User}";
    }

    private Panel CreateUsagePage()
    {
        var page = CreatePage("Consumo");
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(PageMargin, 8, PageMargin, 24),
            BackColor = UiColors.Background,
            Margin = Padding.Empty
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        LimitContentWidth(panel, 1100);

        var description = new Label
        {
            Text = "Límites orientativos; no detienen el TTS. Cada proveedor informa sus propias unidades.",
            Tag = "hint",
            Dock = DockStyle.Fill,
            ForeColor = UiColors.Muted,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = Padding.Empty
        };
        usageProviderList.DropDownStyle = ComboBoxStyle.DropDownList;
        usageProviderList.Width = 190;
        usageProviderList.Height = 40;
        usageProviderList.Margin = Padding.Empty;
        usageProviderList.Items.Add("Amazon Polly");
        usageProviderList.Items.Add("Windows local");
        usageProviderList.Items.Add("Fish Audio");
        usageProviderList.Items.Add("ElevenLabs");
        usageProviderList.Items.Add("TTS.Monster");
        usageProviderList.SelectedIndex = 0;
        usageMonthlyLimit.Minimum = 0;
        usageMonthlyLimit.Maximum = 1_000_000_000_000m;
        usageMonthlyLimit.ThousandsSeparator = true;
        usageMonthlyLimit.AutoSize = false;
        usageMonthlyLimit.Width = 190;
        usageMonthlyLimit.Height = 40;
        usageMonthlyLimit.TextAlign = HorizontalAlignment.Center;
        usageMonthlyLimit.Margin = Padding.Empty;
        usageMonthlyLimit.SetLabel("Límite mensual");
        var editor = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Padding = new Padding(0, 8, 0, 0)
        };
        var providerField = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 0, 12, 0)
        };
        providerField.Controls.Add(new Label
        {
            Text = "Proveedor",
            AutoSize = true,
            Margin = new Padding(0, 10, 8, 0)
        });
        providerField.Controls.Add(usageProviderList);
        var limitField = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 0, 8, 0)
        };
        limitField.Controls.Add(new Label
        {
            Text = "Límite mensual",
            AutoSize = true,
            Margin = new Padding(0, 10, 8, 0)
        });
        limitField.Controls.Add(usageMonthlyLimit);
        var saveLimit = CreatePrimaryButton("Guardar límite");
        saveLimit.MinimumSize = new Size(140, 40);
        saveLimit.Width = 140;
        saveLimit.Height = 40;
        saveLimit.Margin = new Padding(0);
        saveLimit.Click += (_, _) => SaveUsageLimit();
        editor.Controls.Add(providerField);
        editor.Controls.Add(limitField);
        editor.Controls.Add(saveLimit);
        usageProviderList.SelectedIndexChanged += (_, _) =>
        {
            UpdateUsageLimitInput();
            RefreshUsageGrid();
        };
        usageWarningLabel.Dock = DockStyle.Fill;
        usageWarningLabel.TextAlign = ContentAlignment.MiddleLeft;
        usageWarningLabel.ForeColor = UiColors.Muted;
        usageWarningLabel.Tag = "hint";
        usageGrid.Dock = DockStyle.Fill;
        usageGrid.ReadOnly = true;
        usageGrid.AllowUserToAddRows = false;
        usageGrid.AllowUserToDeleteRows = false;
        usageGrid.AllowUserToResizeRows = false;
        usageGrid.ShowCellToolTips = false;
        usageGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        usageGrid.BackgroundColor = UiColors.Background;
        usageGrid.BorderStyle = BorderStyle.None;
        usageGrid.ColumnHeadersHeight = 38;
        usageGrid.EnableHeadersVisualStyles = false;
        usageGrid.MultiSelect = false;
        usageGrid.RowHeadersVisible = false;
        usageGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        usageGrid.GridColor = UiColors.Border;
        usageGrid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiColors.RaisedSurface,
            ForeColor = UiColors.Text,
            SelectionBackColor = UiColors.SelectedNavigation,
            SelectionForeColor = UiColors.Accent
        };
        usageGrid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiColors.Surface,
            ForeColor = UiColors.Text,
            SelectionBackColor = UiColors.Surface,
            SelectionForeColor = UiColors.Text
        };
        usageGrid.Columns.Add("provider", "Proveedor");
        usageGrid.Columns.Add("monthUsage", "Mes: uso / límite");
        usageGrid.Columns.Add("remaining", "Restante");
        usageGrid.Columns.Add("progress", "Avance");
        usageGrid.Columns.Add("monthRequests", "Solicitudes del mes");
        usageGrid.Columns.Add("total", "Total: caracteres / solicitudes");
        usageGrid.Columns["provider"]!.FillWeight = 18;
        usageGrid.Columns["monthUsage"]!.FillWeight = 21;
        usageGrid.Columns["remaining"]!.FillWeight = 15;
        usageGrid.Columns["progress"]!.FillWeight = 12;
        usageGrid.Columns["monthRequests"]!.FillWeight = 17;
        usageGrid.Columns["total"]!.FillWeight = 22;
        usageGrid.RowsDefaultCellStyle = new DataGridViewCellStyle(usageGrid.DefaultCellStyle);
        usageGrid.AlternatingRowsDefaultCellStyle =
            new DataGridViewCellStyle(usageGrid.DefaultCellStyle)
            {
                BackColor = UiColors.Surface
            };
        foreach (DataGridViewColumn column in usageGrid.Columns)
            column.DefaultCellStyle = new DataGridViewCellStyle(usageGrid.DefaultCellStyle);

        balanceGrid.Dock = DockStyle.Fill;
        balanceGrid.ReadOnly = true;
        balanceGrid.AllowUserToAddRows = false;
        balanceGrid.AllowUserToDeleteRows = false;
        balanceGrid.AllowUserToResizeRows = false;
        balanceGrid.ShowCellToolTips = false;
        balanceGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        balanceGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        balanceGrid.BackgroundColor = UiColors.Background;
        balanceGrid.BorderStyle = BorderStyle.None;
        balanceGrid.ColumnHeadersHeight = 38;
        balanceGrid.EnableHeadersVisualStyles = false;
        balanceGrid.MultiSelect = false;
        balanceGrid.RowHeadersVisible = false;
        balanceGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        balanceGrid.GridColor = UiColors.Border;
        balanceGrid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiColors.RaisedSurface,
            ForeColor = UiColors.Text,
            SelectionBackColor = UiColors.SelectedNavigation,
            SelectionForeColor = UiColors.Accent,
            WrapMode = DataGridViewTriState.True
        };
        balanceGrid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiColors.Surface,
            ForeColor = UiColors.Text,
            SelectionBackColor = UiColors.Surface,
            SelectionForeColor = UiColors.Text
        };
        balanceGrid.Columns.Add("balanceProvider", "Proveedor");
        balanceGrid.Columns.Add("balanceAmount", "Saldo / uso informado");
        balanceGrid.Columns.Add("balanceDetails", "Plan, reinicio y estado");
        balanceGrid.Columns["balanceProvider"]!.FillWeight = 20;
        balanceGrid.Columns["balanceAmount"]!.FillWeight = 38;
        balanceGrid.Columns["balanceDetails"]!.FillWeight = 42;
        balanceGrid.RowsDefaultCellStyle = new DataGridViewCellStyle(balanceGrid.DefaultCellStyle);
        balanceGrid.AlternatingRowsDefaultCellStyle =
            new DataGridViewCellStyle(balanceGrid.DefaultCellStyle)
            {
                BackColor = UiColors.Surface
            };
        foreach (DataGridViewColumn column in balanceGrid.Columns)
            column.DefaultCellStyle = new DataGridViewCellStyle(balanceGrid.DefaultCellStyle);

        var balanceHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = UiColors.Background
        };
        balanceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        balanceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        balanceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        balanceHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var balanceTitle = new Label
        {
            Text = "Saldos de proveedores",
            AutoSize = false,
            Tag = "field",
            Dock = DockStyle.Fill,
            ForeColor = UiColors.Text,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, 12, 0)
        };
        var refreshBalances = CreatePrimaryButton("Actualizar saldos");
        refreshBalances.MinimumSize = new Size(140, 40);
        refreshBalances.Width = 140;
        refreshBalances.Height = 40;
        refreshBalances.Anchor = AnchorStyles.None;
        refreshBalances.Margin = Padding.Empty;
        refreshBalances.Click += async (_, _) =>
            await RefreshProviderBalancesAsync(refreshBalances);
        balanceStatusLabel.Dock = DockStyle.Fill;
        balanceStatusLabel.Text = "Aún no consultados.";
        balanceStatusLabel.ForeColor = UiColors.Muted;
        balanceStatusLabel.TextAlign = ContentAlignment.MiddleLeft;
        balanceStatusLabel.Margin = new Padding(12, 0, 0, 0);
        balanceStatusLabel.Tag = "hint";
        balanceHeader.Controls.Add(balanceTitle, 0, 0);
        balanceHeader.Controls.Add(refreshBalances, 1, 0);
        balanceHeader.Controls.Add(balanceStatusLabel, 2, 0);

        panel.Controls.Add(description, 0, 0);
        panel.Controls.Add(editor, 0, 1);
        panel.Controls.Add(usageWarningLabel, 0, 2);
        panel.Controls.Add(usageGrid, 0, 3);
        panel.Controls.Add(balanceHeader, 0, 4);
        panel.Controls.Add(balanceGrid, 0, 5);
        page.Controls.Add(panel);
        UpdateUsageLimitInput();
        RefreshUsageGrid();
        return page;
    }

    private void RefreshUsageGrid()
    {
        usageGrid.SuspendLayout();
        try
        {
            var selectedGridProvider = usageGrid.CurrentRow?.Cells["provider"].Value?.ToString();
            usageGrid.Rows.Clear();
            var summaries = usageTracker.GetSummary();
            foreach (var summary in summaries)
            {
                if (!usageProviderList.Items.Cast<string>().Contains(
                        summary.Provider, StringComparer.OrdinalIgnoreCase))
                    usageProviderList.Items.Add(summary.Provider);
            }

            var selectedProvider = usageProviderList.SelectedItem?.ToString() ?? "Amazon Polly";
            var summaryForSelection = summaries.FirstOrDefault(summary =>
                summary.Provider.Equals(selectedProvider, StringComparison.OrdinalIgnoreCase));
            var limit = GetProviderMonthlyLimit(selectedProvider);
            var monthCharacters = summaryForSelection?.MonthCharacters ?? 0;
            var remaining = limit > 0 ? Math.Max(0, limit - monthCharacters) : 0;
            var progress = limit > 0 ? monthCharacters / (double)limit : 0;

            var providers = usageProviderList.Items.Cast<string>().ToArray();
            foreach (var provider in providers)
            {
                var summary = summaries.FirstOrDefault(item =>
                    item.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase));
                var providerLimit = GetProviderMonthlyLimit(provider);
                var providerMonthCharacters = summary?.MonthCharacters ?? 0;
                usageGrid.Rows.Add(
                    provider,
                    $"{providerMonthCharacters:N0} / {(providerLimit > 0 ? providerLimit.ToString("N0") : "Sin límite")}",
                    providerLimit > 0
                        ? Math.Max(0, providerLimit - providerMonthCharacters).ToString("N0")
                        : "—",
                    providerLimit > 0 ? (providerMonthCharacters / (double)providerLimit).ToString("P0") : "—",
                    (summary?.MonthRequests ?? 0).ToString("N0"),
                    $"{(summary?.TotalCharacters ?? 0):N0} / {(summary?.TotalRequests ?? 0):N0}");
            }

            if (selectedGridProvider is not null)
            {
                foreach (DataGridViewRow row in usageGrid.Rows)
                {
                    if (string.Equals(
                            row.Cells["provider"].Value?.ToString(),
                            selectedGridProvider,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        usageGrid.CurrentCell = row.Cells["provider"];
                        break;
                    }
                }
            }

            usageWarningLabel.ForeColor = limit > 0 && progress >= 1
                ? UiColors.Error
                : limit > 0 && progress >= 0.8
                    ? UiColors.Warning
                    : UiColors.Muted;
            usageWarningLabel.Text = limit <= 0
                ? $"Sin límite mensual configurado para {selectedProvider}."
                : progress >= 1
                    ? $"Límite mensual alcanzado o superado para {selectedProvider}; el TTS seguirá funcionando."
                    : progress >= 0.8
                        ? $"Aviso: usaste {progress:P0} del cupo de {selectedProvider}; quedan {remaining:N0} caracteres."
                        : $"Quedan {remaining:N0} caracteres del cupo mensual de {selectedProvider} ({progress:P0} usado).";
        }
        finally
        {
            usageGrid.ResumeLayout();
        }
    }

    private async Task RefreshProviderBalancesAsync(Button refreshButton)
    {
        refreshButton.Enabled = false;
        balanceStatusLabel.Text = "Consultando...";
        balanceStatusLabel.ForeColor = UiColors.Muted;
        try
        {
            var providers = new[]
            {
                TtsProvider.FishAudio,
                TtsProvider.ElevenLabs,
                TtsProvider.TtsMonster
            };
            var rows = await Task.WhenAll(
                providers.Select(LoadProviderBalanceRowAsync));

            balanceGrid.Rows.Clear();
            balanceGrid.Rows.Add(
                "Amazon Polly",
                "No consultado por la app",
                "Revisá el saldo y la facturación desde la consola de AWS.");
            foreach (var row in rows)
                balanceGrid.Rows.Add(row.Provider, row.Amount, row.Details);

            var failedProviders = rows.Count(row => row.Failed);
            balanceStatusLabel.Text = failedProviders == 0
                ? $"Actualizado {DateTime.Now:g}."
                : $"Actualizado {DateTime.Now:g}; {failedProviders} consulta(s) fallaron.";
            if (failedProviders > 0)
                balanceStatusLabel.ForeColor = UiColors.Warning;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            refreshButton.Enabled = true;
        }
    }

    private async Task<(string Provider, string Amount, string Details, bool Failed)>
        LoadProviderBalanceRowAsync(TtsProvider provider)
    {
        var providerName = GetProviderName(provider);
        if (string.IsNullOrWhiteSpace(GetProviderApiKey(provider)))
            return (providerName, "No configurado", "Ingresá la API key/token en Motor TTS.", false);

        try
        {
            var balance = await engine.GetCloudAccountBalanceAsync(provider, cancellation.Token);
            return (
                providerName,
                FormatProviderBalance(balance),
                FormatProviderBalanceDetails(balance),
                false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var message = ex.Message.Contains("HTTP 429", StringComparison.Ordinal)
                ? $"{providerName} limitó las consultas (demasiadas solicitudes seguidas). Esperá un minuto y volvé a actualizar."
                : ex.Message;
            return (providerName, "No se pudo consultar", message, true);
        }
    }

    private static string FormatProviderBalance(TtsAccountBalance balance)
    {
        if (balance.CharactersUsed is long used &&
            balance.CharacterAllowance is long allowance &&
            balance.CharactersRemaining is long remaining)
        {
            var usage = $"{used:N0} / {allowance:N0} caracteres";
            return remaining >= 0
                ? $"{usage}; quedan {remaining:N0}"
                : $"{usage}; excedido por {Math.Abs(remaining):N0}";
        }

        var credit = balance.ApiCreditBalance is null
            ? "saldo de crédito no informado"
            : $"crédito API informado: {balance.ApiCreditBalance}";
        var package = balance.PackageBalance is long packageBalance &&
            balance.PackageTotal is long packageTotal
                ? $"; saldo del paquete: {packageBalance:N0} / {packageTotal:N0} unidades"
                : "";
        var extra = balance.PackageExtraBalance is long extraBalance && extraBalance > 0
            ? $"; saldo extra: {extraBalance:N0} unidades"
            : "";
        var freeCredit = balance.HasFreeCredit switch
        {
            true => "; beneficio de crédito gratuito: disponible",
            false => "; beneficio de crédito gratuito: no disponible",
            _ => ""
        };
        return $"{credit}{package}{extra}{freeCredit}";
    }

    private static string FormatProviderBalanceDetails(TtsAccountBalance balance)
    {
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(balance.Plan))
            details.Add($"Plan: {balance.Plan}");
        if (!string.IsNullOrWhiteSpace(balance.AccountStatus))
            details.Add($"Estado: {balance.AccountStatus}");
        if (balance.RenewsAt is DateTimeOffset renewal)
        {
            var now = DateTimeOffset.Now;
            if (renewal > now)
            {
                details.Add($"Renueva/reinicia: {renewal.ToLocalTime():g}");
            }
            else if (string.Equals(balance.Provider, "Fish Audio", StringComparison.OrdinalIgnoreCase))
            {
                // Fish reinicia los creditos del plan cada mes; se estima desde la fecha de referencia.
                var months = 1;
                var next = renewal.AddMonths(months);
                while (next <= now && months < 1200)
                    next = renewal.AddMonths(++months);
                details.Add($"Reinicio mensual estimado: {next.ToLocalTime():g} (aprox.)");
            }
            else
            {
                details.Add($"Fecha informada por el proveedor: {renewal.ToLocalTime():g} (ya pasó)");
            }
        }
        else if (string.Equals(balance.Provider, "Fish Audio", StringComparison.OrdinalIgnoreCase))
            details.Add("La API de Fish Audio no informa la fecha de reinicio del paquete");
        return details.Count > 0
            ? string.Join(" · ", details)
            : "El proveedor no informó plan, estado ni fecha de reinicio.";
    }

    private long GetProviderMonthlyLimit(string provider)
    {
        var configuredProvider = config.ProviderMonthlyCharacterLimits.Keys.FirstOrDefault(key =>
            key.Equals(provider, StringComparison.OrdinalIgnoreCase));
        return configuredProvider is not null &&
               config.ProviderMonthlyCharacterLimits.TryGetValue(configuredProvider, out var limit)
            ? Math.Max(0, limit)
            : 0;
    }

    private void UpdateUsageLimitInput()
    {
        if (usageProviderList.SelectedItem is not string provider)
            return;
        usageMonthlyLimit.Value = Math.Min(
            usageMonthlyLimit.Maximum,
            GetProviderMonthlyLimit(provider));
    }

    private void SaveUsageLimit()
    {
        if (usageProviderList.SelectedItem is not string provider)
            return;

        foreach (var key in config.ProviderMonthlyCharacterLimits.Keys
                     .Where(key => key.Equals(provider, StringComparison.OrdinalIgnoreCase))
                     .ToArray())
            config.ProviderMonthlyCharacterLimits.Remove(key);
        config.ProviderMonthlyCharacterLimits[provider] = (long)usageMonthlyLimit.Value;
        try
        {
            config.Save();
            RefreshUsageGrid();
            statusLabel.Text = $"Límite mensual guardado para {provider}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "No se pudo guardar el límite mensual",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private const int PageMargin = 32;
    // Ancho extra del visor de scroll: queda recortado, asi la barra no se ve.
    private const int HiddenScrollbarWidth = 48;
    private static readonly Dictionary<TableLayoutPanel, TableLayoutPanel> activeCards = new();
    private static readonly Dictionary<TableLayoutPanel, Panel> formContentPanels = new();
    private static readonly HashSet<TableLayoutPanel> layingOutFormCards = new();

    private static Panel CreatePage(string title)
    {
        return new Panel
        {
            BackColor = UiColors.Background,
            Padding = new Padding(0),
            Tag = title
        };
    }

    // Limita el ancho del contenido y lo alinea a la izquierda, para que los
    // campos no se estiren a todo el ancho de la ventana.
    private static void LimitContentWidth(TableLayoutPanel panel, int maxWidth)
    {
        void Apply()
        {
            var right = Math.Max(PageMargin, panel.ClientSize.Width - PageMargin - maxWidth);
            if (panel.Padding.Right != right)
                panel.Padding = new Padding(
                    PageMargin, panel.Padding.Top, right, panel.Padding.Bottom);
        }

        panel.ClientSizeChanged += (_, _) => Apply();
        Apply();
    }

    private static TableLayoutPanel CreateFormPanel(Control page)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 1,
            Padding = new Padding(PageMargin, 8, PageMargin, 24),
            BackColor = UiColors.Background
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // "clip" recorta al visor: el visor es mas ancho que el area visible, asi que
        // su barra de scroll queda fuera y no se ve. El scroll sigue funcionando
        // (rueda del mouse, ver WheelScrollFilter).
        var clip = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            BackColor = UiColors.Background
        };

        var viewport = new Panel
        {
            Location = Point.Empty,
            AutoScroll = true,
            BackColor = UiColors.Background
        };

        var content = new Panel
        {
            Location = Point.Empty,
            BackColor = UiColors.Background
        };
        viewport.Controls.Add(content);
        clip.Controls.Add(viewport);
        panel.Controls.Add(clip, 0, 0);
        formContentPanels[panel] = content;
        clip.SizeChanged += (_, _) =>
        {
            viewport.SetBounds(
                0, 0, clip.ClientSize.Width + HiddenScrollbarWidth, clip.ClientSize.Height);
            LayoutFormCards(panel);
        };
        content.ControlAdded += (_, e) =>
        {
            if (e.Control is { } child)
                child.SizeChanged += (_, _) => LayoutFormCards(panel);
        };

        page.Controls.Add(panel);
        return panel;
    }

    private static void LayoutFormCards(TableLayoutPanel panel)
    {
        if (!formContentPanels.TryGetValue(panel, out var content) ||
            !layingOutFormCards.Add(panel))
            return;

        try
        {
            var viewportWidth = content.Parent?.Parent?.ClientSize.Width ?? 0;
            var width = viewportWidth;
            var top = 0;
            for (var index = 0; index < content.Controls.Count; index++)
            {
                var card = content.Controls[index];
                card.MinimumSize = new Size(width, card.MinimumSize.Height);
                card.Width = width;
                card.Location = new Point(0, top);
                top += card.Height + card.Margin.Vertical;
            }

            content.Size = new Size(width, top);
        }
        finally
        {
            layingOutFormCards.Remove(panel);
        }
    }

    // Con las barras ocultas, la rueda del mouse scrollea la pagina que esta bajo el cursor
    // sin importar que control tenga el foco.
    private sealed class WheelScrollFilter : IMessageFilter
    {
        private const int WmMouseWheel = 0x020A;
        private readonly Form owner;

        public WheelScrollFilter(Form owner)
        {
            this.owner = owner;
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WmMouseWheel || !owner.Visible)
                return false;

            var source = Control.FromHandle(m.HWnd);
            if (source is null || !(ReferenceEquals(source, owner) || owner.Contains(source)))
                return false;

            var delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            var cursor = Cursor.Position;
            foreach (var content in formContentPanels.Values)
            {
                if (content.Parent is not Panel viewport ||
                    viewport.Parent is not Control clip ||
                    !clip.Visible)
                    continue;
                if (!clip.RectangleToScreen(clip.ClientRectangle).Contains(cursor))
                    continue;

                var current = -viewport.AutoScrollPosition.Y;
                viewport.AutoScrollPosition = new Point(0, Math.Max(0, current - delta / 2));
                return true;
            }

            return false;
        }
    }

    // Crea una tarjeta (grupo con borde) dentro del panel. Todo lo que se agregue
    // con AddField / AddHint / AddControl a partir de aca va dentro de la tarjeta.
    private static TableLayoutPanel BeginCard(TableLayoutPanel panel, string? heading)
    {
        var card = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(20, 16, 20, 8),
            Margin = new Padding(0, 0, 0, 16),
            BackColor = UiColors.Surface,
            Tag = "card"
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(UiColors.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        if (!string.IsNullOrEmpty(heading))
        {
            card.Controls.Add(new Label
            {
                Text = heading,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 30,
                Margin = new Padding(0, 0, 0, 6),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = UiFont(13f, FontStyle.Bold),
                ForeColor = UiColors.Accent,
                Tag = "section"
            });
        }

        if (formContentPanels.TryGetValue(panel, out var content))
        {
            var width = content.Parent?.Parent?.ClientSize.Width ?? 0;
            card.MinimumSize = new Size(width, 0);
            card.Width = width;
            content.Controls.Add(card);
            LayoutFormCards(panel);
        }
        else
        {
            var rowIndex = panel.Controls.Count;
            if (panel.RowStyles.Count <= rowIndex)
                panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            else
                panel.RowStyles[rowIndex].SizeType = SizeType.AutoSize;
            panel.RowCount = Math.Max(panel.RowCount, rowIndex + 1);
            panel.Controls.Add(card, 0, rowIndex);
        }
        activeCards[panel] = card;
        return card;
    }

    private static TableLayoutPanel GetContainer(TableLayoutPanel panel) =>
        activeCards.TryGetValue(panel, out var card) ? card : panel;

    private static void AddControl(TableLayoutPanel panel, Control control) =>
        GetContainer(panel).Controls.Add(control);

    private static void AddField(TableLayoutPanel panel, string labelText, Control control)
    {
        var host = GetContainer(panel);
        host.Controls.Add(new Label
        {
            Text = labelText,
            Font = UiFont(10.5f, FontStyle.Bold),
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 26,
            Margin = new Padding(0, 6, 0, 4),
            TextAlign = ContentAlignment.BottomLeft,
            ForeColor = UiColors.Text,
            Tag = "field"
        });

        Control item = control;
        if (control is NumericInput numeric)
        {
            numeric.SetLabel(labelText);
            numeric.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            numeric.Width = 200;
            numeric.Height = 40;
        }
        else
        {
            if (control is TextBox textBox)
                item = new TextInputBox(textBox);
            item.Dock = DockStyle.Top;
            item.Height = 40;
        }

        item.Margin = new Padding(0, 0, 0, 10);
        host.Controls.Add(item);
    }

    private static void AddHint(TableLayoutPanel panel, string text)
    {
        var host = GetContainer(panel);
        var hint = new Label
        {
            Text = text,
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(480, 0),
            Margin = new Padding(0, 0, 0, 12),
            ForeColor = UiColors.Muted,
            Tag = "hint"
        };
        void UpdateHintWidth()
        {
            var width = host.ClientSize.Width - host.Padding.Horizontal - 12;
            if (width > 0)
                hint.MaximumSize = new Size(Math.Max(220, width), 0);
        }
        host.SizeChanged += (_, _) => UpdateHintWidth();
        UpdateHintWidth();
        host.Controls.Add(hint);
    }

    private static void AddSectionHeading(TableLayoutPanel panel, string text) =>
        BeginCard(panel, text);

    // Barra inferior fija con las acciones de la pagina (siempre visible, sin scroll).
    private static Panel CreateActionBar(params Control[] buttons)
    {
        var bar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 72,
            Padding = new Padding(PageMargin, 14, PageMargin, 14),
            BackColor = UiColors.Surface,
            Tag = "actionBar"
        };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = UiColors.Surface
        };
        foreach (var button in buttons)
            flow.Controls.Add(button);
        bar.Controls.Add(flow);
        bar.Paint += (_, e) =>
        {
            using var pen = new Pen(UiColors.Border);
            e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0);
        };
        return bar;
    }

    private static Button CreateButton(string text)
    {
        return new Button
        {
            Text = text,
            Height = 40,
            MinimumSize = new Size(140, 40),
            Margin = new Padding(0, 2, 10, 2),
            BackColor = UiColors.RaisedSurface,
            ForeColor = UiColors.Text,
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
            Tag = "secondary"
        };
    }

    private static Button CreatePrimaryButton(string text)
    {
        var button = CreateButton(text);
        button.Tag = "primary";
        button.BackColor = UiColors.Accent;
        button.ForeColor = UiColors.PrimaryText;
        return button;
    }

    private static string GetUiFontFamily()
    {
        using var installedFonts = new InstalledFontCollection();
        return installedFonts.Families.Any(font =>
                   font.Name.Equals("Segoe UI Variable", StringComparison.OrdinalIgnoreCase))
            ? "Segoe UI Variable"
            : SystemFonts.MessageBoxFont?.FontFamily.Name ?? "Segoe UI";
    }

    private static List<string> Split(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => v.Trim())
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void ApplyTheme()
    {
        BackColor = UiColors.Background;
        ForeColor = UiColors.Text;
        foreach (Control control in Controls)
            ThemeControlTree(control, UiColors.Background, UiColors.Surface,
                UiColors.Text, UiColors.Muted);

        statusStrip.BackColor = UiColors.Surface;
        statusStrip.ForeColor = UiColors.Text;
        statusLabel.ForeColor = UiColors.Text;
        awsStatusLabel.ForeColor = UiColors.Muted;
        balanceStatusLabel.ForeColor = balanceStatusLabel.Text.Contains(
            "fallaron", StringComparison.OrdinalIgnoreCase)
            ? UiColors.Warning
            : UiColors.Muted;
        pageHost.BackColor = UiColors.Background;
        navigation.BackColor = UiColors.Surface;
        ApplyDataGridTheme(usageGrid);
        ApplyDataGridTheme(balanceGrid);

        foreach (var (page, button) in pages)
        {
            button.BackColor = page.Visible
                ? UiColors.SelectedNavigation
                : UiColors.Surface;
            button.ForeColor = page.Visible ? UiColors.Accent : UiColors.Muted;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = page.Visible
                ? UiColors.SelectedNavigation
                : UiColors.RaisedSurface;
            button.FlatAppearance.MouseDownBackColor = UiColors.SelectedNavigation;
        }

        if (themeToggleButton is not null)
            themeToggleButton.Text = useDarkTheme ? "Usar tema claro" : "Usar tema oscuro";

        UpdateTwitchConnectionButton();
        UpdateKickConnectionButton();
        RefreshUsageGrid();
        ApplyWindowTheme();
    }

    private void ToggleTheme()
    {
        var nextTheme = !useDarkTheme;
        config.UseDarkTheme = nextTheme;
        try
        {
            config.Save();
        }
        catch (Exception ex)
        {
            config.UseDarkTheme = useDarkTheme;
            MessageBox.Show(this, ex.Message, "No se pudo guardar el tema",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        useDarkTheme = nextTheme;
        ApplyTheme();
    }

    private static void ApplyDataGridTheme(DataGridView grid)
    {
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.RowTemplate.Height = 34;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
        grid.BackgroundColor = UiColors.Background;
        grid.GridColor = UiColors.Border;
        grid.DefaultCellStyle.BackColor = UiColors.RaisedSurface;
        grid.DefaultCellStyle.ForeColor = UiColors.Text;
        grid.DefaultCellStyle.SelectionBackColor = UiColors.SelectedNavigation;
        grid.DefaultCellStyle.SelectionForeColor = UiColors.Accent;
        grid.DefaultCellStyle.Font = UiFont(10f);
        grid.ColumnHeadersDefaultCellStyle.BackColor = UiColors.Surface;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = UiColors.Text;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = UiColors.Surface;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = UiColors.Text;
        grid.ColumnHeadersDefaultCellStyle.Font = UiFont(10.5f, FontStyle.Bold);
        grid.RowsDefaultCellStyle.BackColor = UiColors.RaisedSurface;
        grid.RowsDefaultCellStyle.ForeColor = UiColors.Text;
        grid.AlternatingRowsDefaultCellStyle.BackColor = UiColors.Surface;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = UiColors.Text;

        foreach (DataGridViewColumn column in grid.Columns)
        {
            column.DefaultCellStyle.BackColor = UiColors.RaisedSurface;
            column.DefaultCellStyle.ForeColor = UiColors.Text;
            column.DefaultCellStyle.SelectionBackColor = UiColors.SelectedNavigation;
            column.DefaultCellStyle.SelectionForeColor = UiColors.Accent;
            column.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
        }
    }

    private sealed class NumericInput : Panel
    {
        private readonly NumericUpDown valueModel = new();
        private readonly TextBox editor = new();
        private readonly NumericStepButton decrementButton;
        private readonly NumericStepButton incrementButton;
        private readonly ToolTip stepToolTip = new();

        public NumericInput()
        {
            Tag = "numericInput";
            AccessibleRole = AccessibleRole.SpinButton;
            Height = 40;
            MinimumSize = new Size(100, 40);
            Padding = new Padding(1);
            BackColor = UiColors.Input;
            Paint += (_, e) =>
            {
                using var border = new Pen(editor.Focused ? UiColors.Accent : UiColors.Border);
                e.Graphics.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = UiColors.Input,
                Tag = "numericInput"
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38));

            editor.Dock = DockStyle.None;
            editor.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            editor.Margin = new Padding(4, 0, 4, 0);
            editor.BorderStyle = BorderStyle.None;
            editor.TextAlign = HorizontalAlignment.Center;
            editor.BackColor = UiColors.Input;
            editor.ForeColor = UiColors.Text;
            editor.Font = UiFont(11f);
            editor.AccessibleRole = AccessibleRole.Text;
            editor.Tag = "numericEditor";

            decrementButton = CreateStepButton("−", "Disminuir valor");
            incrementButton = CreateStepButton("+", "Aumentar valor");
            layout.Controls.Add(decrementButton, 0, 0);
            layout.Controls.Add(editor, 1, 0);
            layout.Controls.Add(incrementButton, 2, 0);
            Controls.Add(layout);

            valueModel.ValueChanged += (_, e) =>
            {
                UpdateEditorText();
                ValueChanged?.Invoke(this, e);
            };
            editor.Leave += (_, _) =>
            {
                CommitEditorText();
                Invalidate();
            };
            editor.Enter += (_, _) =>
            {
                editor.SelectAll();
                Invalidate();
            };
            editor.KeyDown += HandleEditorKeyDown;
            Click += (_, _) => editor.Focus();
            layout.Click += (_, _) => editor.Focus();
            UpdateEditorText();
        }

        public event EventHandler? ValueChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public decimal Minimum
        {
            get => valueModel.Minimum;
            set => valueModel.Minimum = value;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public decimal Maximum
        {
            get => valueModel.Maximum;
            set => valueModel.Maximum = value;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public decimal Value
        {
            get => valueModel.Value;
            set => valueModel.Value = value;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public decimal Increment
        {
            get => valueModel.Increment;
            set => valueModel.Increment = value;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int DecimalPlaces
        {
            get => valueModel.DecimalPlaces;
            set => valueModel.DecimalPlaces = value;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ThousandsSeparator
        {
            get => valueModel.ThousandsSeparator;
            set
            {
                valueModel.ThousandsSeparator = value;
                UpdateEditorText();
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public HorizontalAlignment TextAlign
        {
            get => editor.TextAlign;
            set => editor.TextAlign = value;
        }

        public void SetLabel(string label)
        {
            AccessibleName = label;
            AccessibleDescription = label;
            editor.AccessibleName = label;
            var fieldName = label.ToLowerInvariant();
            decrementButton.AccessibleName = $"Disminuir {fieldName}";
            incrementButton.AccessibleName = $"Aumentar {fieldName}";
            stepToolTip.SetToolTip(decrementButton, $"Disminuir {fieldName}");
            stepToolTip.SetToolTip(incrementButton, $"Aumentar {fieldName}");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                valueModel.Dispose();
                stepToolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private NumericStepButton CreateStepButton(string text, string accessibleName)
        {
            var button = new NumericStepButton(text)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(1),
                Padding = Padding.Empty,
                MinimumSize = Size.Empty,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                Font = UiFont(10.5f, FontStyle.Bold),
                BackColor = UiColors.RaisedSurface,
                ForeColor = UiColors.Text,
                Cursor = Cursors.Hand,
                AccessibleName = accessibleName,
                Tag = "numericStep"
            };
            button.FlatAppearance.BorderSize = 0;
            var isIncrement = text == "+";
            button.Click += (_, _) =>
            {
                var nextValue = isIncrement
                    ? Math.Min(valueModel.Maximum, valueModel.Value + valueModel.Increment)
                    : Math.Max(valueModel.Minimum, valueModel.Value - valueModel.Increment);
                valueModel.Value = nextValue;
                editor.Focus();
            };
            return button;
        }

        private sealed class NumericStepButton : Button
        {
            private const int WmPaint = 0x000F;
            private readonly string symbol;

            public NumericStepButton(string symbol)
            {
                this.symbol = symbol;
                Text = string.Empty;
            }

            protected override void WndProc(ref Message message)
            {
                base.WndProc(ref message);
                if (message.Msg != WmPaint || !IsHandleCreated)
                    return;

                using var graphics = Graphics.FromHwnd(Handle);
                TextRenderer.DrawText(
                    graphics,
                    symbol,
                    Font,
                    ClientRectangle,
                    ForeColor,
                    TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding);
            }
        }

        private void HandleEditorKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                CommitEditorText();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                var nextValue = e.KeyCode == Keys.Up
                    ? Math.Min(valueModel.Maximum, valueModel.Value + valueModel.Increment)
                    : Math.Max(valueModel.Minimum, valueModel.Value - valueModel.Increment);
                valueModel.Value = nextValue;
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void CommitEditorText()
        {
            if (decimal.TryParse(
                    editor.Text,
                    NumberStyles.Number,
                    CultureInfo.CurrentCulture,
                    out var parsed))
            {
                valueModel.Value = Math.Clamp(parsed, valueModel.Minimum, valueModel.Maximum);
            }

            UpdateEditorText();
        }

        private void UpdateEditorText()
        {
            var format = ThousandsSeparator ? "N" : "F";
            editor.Text = valueModel.Value.ToString(
                $"{format}{DecimalPlaces}", CultureInfo.CurrentCulture);
        }
    }

    // Caja de texto con borde propio, texto centrado verticalmente y
    // resaltado de foco. Envuelve un TextBox existente (el campo sigue siendo el mismo).
    private sealed class TextInputBox : Panel
    {
        private readonly TextBox editor;

        public TextInputBox(TextBox editor)
        {
            this.editor = editor;
            Tag = "numericInput";
            Height = 40;
            MinimumSize = new Size(100, 40);
            BackColor = UiColors.Input;

            editor.AutoSize = false;
            editor.BorderStyle = BorderStyle.None;
            editor.Tag = "numericEditor";
            editor.BackColor = UiColors.Input;
            editor.ForeColor = UiColors.Text;
            editor.Font = UiFont(11f);
            Controls.Add(editor);

            editor.Enter += (_, _) => Invalidate();
            editor.Leave += (_, _) => Invalidate();
            editor.EnabledChanged += (_, _) => Invalidate();
            editor.FontChanged += (_, _) => PositionEditor();
            Click += (_, _) => editor.Focus();
            PositionEditor();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            PositionEditor();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var border = new Pen(editor.Focused ? UiColors.Accent : UiColors.Border);
            e.Graphics.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }

        private void PositionEditor()
        {
            var textHeight = editor.PreferredHeight;
            editor.SetBounds(
                12,
                Math.Max(0, (ClientSize.Height - textHeight) / 2),
                Math.Max(0, ClientSize.Width - 24),
                textHeight);
        }
    }

    internal sealed class ThemedComboBox : ComboBox
    {
        private const int WmPaint = 0x000F;

        public ThemedComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 34;
            FlatStyle = FlatStyle.Flat;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var isEdit = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
            var highlighted = !isEdit &&
                              (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using var background = new SolidBrush(
                highlighted ? UiColors.SelectedNavigation : UiColors.Input);
            e.Graphics.FillRectangle(background, e.Bounds);

            var itemText = e.Index >= 0 ? GetItemText(Items[e.Index]) : Text;
            TextRenderer.DrawText(
                e.Graphics,
                itemText,
                Font,
                new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height),
                Enabled ? UiColors.Text : UiColors.Muted,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix);
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg == WmPaint && IsHandleCreated)
                PaintDropDownButton();
        }

        private void PaintDropDownButton()
        {
            using var graphics = Graphics.FromHwnd(Handle);
            var width = Math.Min(
                SystemInformation.VerticalScrollBarWidth + 4, ClientSize.Width);
            var bounds = new Rectangle(
                ClientSize.Width - width, 0, width, ClientSize.Height);
            using var background = new SolidBrush(UiColors.Input);
            graphics.FillRectangle(background, bounds);

            var centerX = bounds.Left + bounds.Width / 2;
            var centerY = bounds.Top + bounds.Height / 2;
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var arrowPen = new Pen(Enabled ? UiColors.Muted : UiColors.Border, 1.6f);
            graphics.DrawLines(arrowPen, new[]
            {
                new Point(centerX - 4, centerY - 2),
                new Point(centerX, centerY + 2),
                new Point(centerX + 4, centerY - 2)
            });

            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            using var border = new Pen(Focused || DroppedDown ? UiColors.Accent : UiColors.Border);
            graphics.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string? subAppName, string? subIdList);

    // Barras de scroll oscuras (o claras) segun el tema.
    private static void ApplyScrollbarTheme(Control control)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
            return;

        void Apply()
        {
            try
            {
                _ = SetWindowTheme(
                    control.Handle, useDarkTheme ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch (Exception)
            {
                // Es solo estetico: si falla, queda la barra de scroll del sistema.
            }
        }

        if (control.IsHandleCreated)
            Apply();
        else
            control.HandleCreated += (_, _) => Apply();
    }

    private static void ThemeControlTree(
        Control control, Color background, Color panel, Color text, Color muted)
    {
        var tag = control.Tag?.ToString();
        control.BackColor = tag is "surface" or "card" or "actionBar"
            ? panel
            : tag is "numericInput" or "inputSurface"
                ? UiColors.Input
                : control is Label
                    ? Color.Transparent
                    : control is TableLayoutPanel or FlowLayoutPanel or Panel
                        ? control.Parent?.BackColor ?? background
                        : panel;
        control.Font = control is Label fontLabel
            ? fontLabel.Tag?.ToString() switch
            {
                "field" => UiFont(10.5f, FontStyle.Bold),
                "hint" => UiFont(9.5f),
                "section" => UiFont(13f, FontStyle.Bold),
                "brandTitle" => UiFont(12.5f, FontStyle.Bold),
                "brandSubtitle" => UiFont(9.5f, FontStyle.Bold),
                "pageTitle" => UiFont(22f, FontStyle.Bold),
                "pageSubtitle" => UiFont(10.5f),
                _ => UiFont(10.5f)
            }
            : UiFont(10.5f);
        control.ForeColor = control is Label label
            ? label.Tag?.ToString() switch
            {
                "hint" or "pageSubtitle" or "brandSubtitle" => muted,
                "section" => UiColors.Accent,
                _ => text
            }
            : text;

        if (control is TextBox textBox)
        {
            textBox.BackColor = UiColors.Input;
            textBox.ForeColor = text;
            textBox.Font = UiFont(11f);
            textBox.BorderStyle = textBox.Tag?.ToString() == "numericEditor"
                ? BorderStyle.None
                : BorderStyle.FixedSingle;
        }
        else if (control is ComboBox comboBox)
        {
            comboBox.BackColor = UiColors.Input;
            comboBox.ForeColor = text;
            comboBox.Font = UiFont(11f);
            comboBox.FlatStyle = FlatStyle.Flat;
        }
        else if (control is NumericUpDown numeric)
        {
            numeric.BackColor = UiColors.Input;
            numeric.ForeColor = text;
            numeric.Font = UiFont(11f);
        }
        else if (control is Button button)
        {
            var isNumericStep = button.Tag?.ToString() == "numericStep";
            var isPrimary = button.Tag?.ToString() is "primary" or "connected";
            button.BackColor = isNumericStep
                ? UiColors.RaisedSurface
                : isPrimary ? UiColors.Accent : UiColors.RaisedSurface;
            button.ForeColor = isNumericStep
                ? UiColors.Text
                : isPrimary ? UiColors.PrimaryText : text;
            if (isNumericStep)
                button.Font = UiFont(10.5f, FontStyle.Bold);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = isPrimary || isNumericStep ? 0 : 1;
            button.FlatAppearance.BorderColor = isPrimary ? UiColors.Accent : UiColors.Border;
            button.FlatAppearance.MouseOverBackColor =
                isNumericStep
                    ? UiColors.SelectedNavigation
                    : isPrimary ? UiColors.AccentHover : UiColors.SelectedNavigation;
            button.FlatAppearance.MouseDownBackColor =
                isPrimary || isNumericStep
                    ? UiColors.AccentHover
                    : UiColors.SelectedNavigation;
        }
        else if (control is LinkLabel linkLabel)
        {
            linkLabel.LinkColor = UiColors.Accent;
            linkLabel.ActiveLinkColor = UiColors.AccentHover;
            linkLabel.VisitedLinkColor = UiColors.Accent;
        }
        else if (control is CheckBox checkBox)
        {
            checkBox.BackColor = checkBox.Parent?.BackColor ?? panel;
            checkBox.ForeColor = text;
            checkBox.FlatStyle = FlatStyle.Flat;
            checkBox.FlatAppearance.BorderColor = UiColors.Border;
            checkBox.FlatAppearance.CheckedBackColor = UiColors.Accent;
        }
        else if (control is ListBox listBox)
        {
            listBox.BackColor = UiColors.Input;
            listBox.ForeColor = text;
        }

        if (control is ListBox || control is ScrollableControl { AutoScroll: true })
            ApplyScrollbarTheme(control);
        if (tag is "card" or "numericInput" or "inputSurface" or "actionBar")
            control.Invalidate();

        foreach (Control child in control.Controls)
            ThemeControlTree(child, background, panel, text, muted);
    }

    private void SelectVoice(string voiceId)
    {
        var id = NormalizeVoiceId(voiceId);
        foreach (var voice in voiceList.Items.OfType<PollyVoiceOption>())
        {
            if (voice.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            {
                voiceList.SelectedItem = voice;
                return;
            }
        }
        if (voiceList.Items.Count > 0)
            voiceList.SelectedIndex = 0;
    }

    private void UpdateSupportedEngines(string? preferredEngine = null)
    {
        if (updatingEngineList || voiceList.SelectedItem is not PollyVoiceOption voice)
            return;
        updatingEngineList = true;
        try
        {
            var supported = voice.SupportedEngines;
            var selectedEngine = string.IsNullOrWhiteSpace(preferredEngine)
                ? engineList.Text
                : preferredEngine;
            engineList.Items.Clear();
            foreach (var engine in supported)
                engineList.Items.Add(engine);
            if (supported.Contains(selectedEngine, StringComparer.OrdinalIgnoreCase))
                engineList.Text = selectedEngine;
            else if (engineList.Items.Count > 0)
                engineList.SelectedIndex = 0;
        }
        finally
        {
            updatingEngineList = false;
        }
    }

    private void SelectPage(Panel selectedPage)
    {
        pageHost.SuspendLayout();
        try
        {
            foreach (var (page, button) in pages)
            {
                var isSelected = ReferenceEquals(page, selectedPage);
                if (!isSelected)
                    page.Visible = false;
                button.BackColor = isSelected
                    ? UiColors.SelectedNavigation
                    : UiColors.Surface;
                button.ForeColor = isSelected ? UiColors.Accent : UiColors.Muted;
                button.FlatAppearance.MouseOverBackColor = isSelected
                    ? UiColors.SelectedNavigation
                    : UiColors.RaisedSurface;
                button.Invalidate();
            }

            pageHost.Controls.SetChildIndex(selectedPage, 0);
            selectedPage.Visible = true;
        }
        finally
        {
            pageHost.ResumeLayout(true);
        }

        var title = selectedPage.Tag?.ToString() ?? "TTS";
        pageTitleLabel.Text = title;
        pageSubtitleLabel.Text = title switch
        {
            "Twitch" => "Canal, chat y recompensas",
            "Conexiones" => "Conectá tus cuentas de chat",
            "Motor TTS" => "Elegí la voz que leerá los mensajes",
            "Audio" => "Seleccioná dónde escuchar la voz",
            "Reglas" => "Ajustá límites y filtros del chat",
            "Cola" => "Revisá y controlá los mensajes pendientes",
            "Consumo" => "Uso local y saldos informados por proveedores",
            _ => ""
        };
        UpdatePageHeaderAlignment(selectedPage);
        pageHost.PerformLayout();
        selectedPage.PerformLayout();
        pageHost.Refresh();
    }

    private void UpdatePageHeaderAlignment(Panel selectedPage)
    {
        pageHeader.Padding = new Padding(PageMargin, 16, PageMargin, 4);
    }

    private void SetStatusFromAnyThread(string message)
    {
        if (!IsDisposed && IsHandleCreated)
            BeginInvoke((MethodInvoker)(() => statusLabel.Text = message));
    }

    private static string GetAppVersion() =>
        typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, writable: false);
        var command = key?.GetValue(StartupValueName) as string;
        return string.Equals(command, StartupCommand, StringComparison.OrdinalIgnoreCase);
    }

    private static void SetStartupEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupRegistryKey, writable: true)
                        ?? throw new InvalidOperationException("No se pudo abrir la configuración de inicio de Windows.");
        if (enabled)
            key.SetValue(StartupValueName, StartupCommand, RegistryValueKind.String);
        else
            key.DeleteValue(StartupValueName, throwOnMissingValue: false);
    }

    private const string StartupRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "Zorginta.TTS";
    private static string StartupCommand => $"\"{Application.ExecutablePath}\"";

    private AppConfig.RewardCooldownMode GetRewardCooldownMode() =>
        rewardCooldownMode.SelectedItem is RewardCooldownOption option
            ? option.Value
            : rewardCooldownMode.SelectedValue is AppConfig.RewardCooldownMode mode
                ? mode
                : AppConfig.RewardCooldownMode.None;

    private void SelectRewardCooldownMode(AppConfig.RewardCooldownMode mode)
    {
        if (rewardCooldownMode.DataSource is IEnumerable<RewardCooldownOption> options)
        {
            var option = options.FirstOrDefault(candidate => candidate.Value == mode);
            if (option is not null)
            {
                rewardCooldownMode.SelectedItem = option;
                return;
            }
        }
        rewardCooldownMode.SelectedValue = mode;
    }

    private static string NormalizeVoiceId(string voiceId)
    {
        var decomposed = voiceId.Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposed
                .Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) !=
                             System.Globalization.UnicodeCategory.NonSpacingMark)
                .ToArray())
            .Normalize(System.Text.NormalizationForm.FormC);
    }

    private sealed record RegionOption(string Id, string DisplayName);
    private sealed record RewardCooldownOption(
        string DisplayName,
        AppConfig.RewardCooldownMode Value);

    private static readonly Dictionary<string, DateTime> cooldowns = new(
        StringComparer.OrdinalIgnoreCase);

    private async Task HandleRewardRedemptionAsync(TwitchRewardRedemption redemption)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(
            redemption.UserInput, @"https?://\S+", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        if (text.Length > config.MaxCharacters)
            text = text[..config.MaxCharacters];

        string? rejectionReason = null;
        if (config.BlockedUsers.Any(user =>
                user.Equals(redemption.User, StringComparison.OrdinalIgnoreCase)))
            rejectionReason = "usuario bloqueado";
        else if (text.Length == 0)
            rejectionReason = "texto vacío";
        else if (config.BlockedWords.Any(word =>
                     !string.IsNullOrWhiteSpace(word) &&
                     text.Contains(word, StringComparison.OrdinalIgnoreCase)))
            rejectionReason = "palabra bloqueada";

        if (rejectionReason is null &&
            config.TwitchTtsRewardCooldownMode == AppConfig.RewardCooldownMode.PerUser)
        {
            lock (rewardCooldownsLock)
            {
                if (rewardCooldowns.TryGetValue(redemption.User, out var lastRedemption) &&
                    DateTime.UtcNow - lastRedemption <
                    TimeSpan.FromSeconds(config.TwitchTtsRewardCooldownSeconds))
                    rejectionReason =
                        $"cooldown de {config.TwitchTtsRewardCooldownSeconds} segundos por usuario";
            }
        }

        if (rejectionReason is not null)
        {
            await CancelRedemptionAsync(redemption, rejectionReason);
            return;
        }

        try
        {
            await queue.AddAsync(redemption.User, text, cancellation.Token);
            if (config.TwitchTtsRewardCooldownMode == AppConfig.RewardCooldownMode.PerUser)
            {
                lock (rewardCooldownsLock)
                    rewardCooldowns[redemption.User] = DateTime.UtcNow;
            }
            await channelPoints.SetRedemptionStatusAsync(
                redemption, "FULFILLED", cancellation.Token);
            SetStatusFromAnyThread($"Canje TTS de {redemption.User}: agregado a la cola");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            try
            {
                await channelPoints.SetRedemptionStatusAsync(
                    redemption, "CANCELED", cancellation.Token);
                SetStatusFromAnyThread(
                    $"Canje TTS de {redemption.User}: se canceló y reembolsó ({ex.Message})");
            }
            catch (Exception cancelException)
            {
                SetStatusFromAnyThread(
                    $"Canje TTS de {redemption.User}: error ({ex.Message}); tampoco se pudo reembolsar ({cancelException.Message})");
            }
        }
    }

    private async Task CancelRedemptionAsync(
        TwitchRewardRedemption redemption,
        string reason)
    {
        try
        {
            await channelPoints.SetRedemptionStatusAsync(
                redemption, "CANCELED", cancellation.Token);
            SetStatusFromAnyThread(
                $"Canje TTS de {redemption.User}: cancelado y reembolsado ({reason})");
        }
        catch (Exception ex)
        {
            SetStatusFromAnyThread(
                $"Canje TTS de {redemption.User}: {reason}; no se pudo reembolsar ({ex.Message})");
        }
    }

    private static async Task HandleChatMessageAsync(
        AppConfig config,
        TtsQueue queue,
        string user,
        string message,
        CancellationToken cancellationToken,
        Action<string> onCooldown)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;
        if (config.IgnoredBots.Any(bot =>
                bot.Equals(user, StringComparison.OrdinalIgnoreCase)))
            return;
        if (string.IsNullOrWhiteSpace(config.Command))
            return;
        if (!message.StartsWith(config.Command, StringComparison.OrdinalIgnoreCase))
            return;
        if (message.Length > config.Command.Length &&
            !char.IsWhiteSpace(message[config.Command.Length]))
            return;
        if (config.BlockedUsers.Any(blocked =>
                blocked.Equals(user, StringComparison.OrdinalIgnoreCase)))
            return;

        var text = message[config.Command.Length..].Trim();
        text = System.Text.RegularExpressions.Regex.Replace(
            text, @"https?://\S+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        if (text.Length > config.MaxCharacters)
            text = text[..config.MaxCharacters];
        if (text.Length == 0)
            return;
        if (config.BlockedWords.Any(word =>
                !string.IsNullOrWhiteSpace(word) &&
                text.Contains(word, StringComparison.OrdinalIgnoreCase)))
            return;
        if (cooldowns.TryGetValue(user, out var last) &&
            DateTime.UtcNow - last < TimeSpan.FromSeconds(config.CooldownSeconds))
        {
            onCooldown(text);
            return;
        }

        cooldowns[user] = DateTime.UtcNow;
        await queue.AddAsync(user, text, cancellationToken);
    }

    private void AddCooldownNotice(string user, string text)
    {
        lock (cooldownNoticesLock)
        {
            cooldownNotices.Enqueue($"Ignorado (cooldown): {user}: {text}");
            while (cooldownNotices.Count > 10)
                cooldownNotices.Dequeue();
        }
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }
}