using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Formats.Asn1;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Microsoft.Win32;
using PLCcom.Mqtt.Broker;
using PLCcom.Mqtt.Diagnostics;
using PLCcom.Mqtt.Pki;

namespace PLCcom.Mqtt.SampleApplications.Broker;

// The broker tool's single window. It is a friendly shell around the PLCcom.Mqtt.Broker
// SDK: the listener grid and the TLS/access panel describe how the broker should listen,
// the code-behind turns that into broker options and starts/stops the runtime, and the
// admin tab plus the log surface show what the running broker is doing. The protocol and
// routing all live in the SDK; this file is only configuration, presentation and lifecycle.
internal partial class MainWindow : Window
{
    // Alias of the self-signed identity the broker offers for TLS listeners by default.
    private const string DefaultOwnCertificateAlias = "PLCcom.Mqtt.Tools.Broker";
    private const string WebSocketPath = "/mqtt";

    // --- Configuration and runtime state --------------------------------------
    private readonly ObservableCollection<ListenerRow> listenerRows = new ObservableCollection<ListenerRow>();
    private readonly ObservableCollection<StatisticRow> statisticRows = new ObservableCollection<StatisticRow>();
    private readonly PlccomMqttPkiStore brokerPkiStore;
    private PlccomMqttBroker broker;          // null while stopped
    private bool german;
    private bool dark = true;
    // Guards Start/Stop against re-entry while an async start or stop is in flight.
    private bool operationInProgress;

    // --- Log output cap --------------------------------------------------------
    // Log output is capped to avoid unbounded memory growth (especially with DEBUG payloads).
    private const int DefaultMaxLogLines = 5000;
    private const int LogTrimBatch = 200;
    private int maxLogLines = DefaultMaxLogLines;
    private int logLineCount;
    // Detached large log viewer; null while closed. It mirrors the docked log live
    // and holds no history of its own, so the max-lines cap keeps applying.
    private LogWindow logWindow;

    // True while the constructor runs. SaveSettings is suppressed until it clears so control
    // events firing during construction cannot overwrite the stored settings with defaults.
    private bool initializing = true;

    public MainWindow()
    {
        // Same careful order as the client tool: build controls, seed options, restore
        // settings, guarantee at least one listener exists, then translate and theme.
        brokerPkiStore = new PlccomMqttPkiStore(DefaultPkiDirectory());
        InitializeComponent();
        ListenerGrid.ItemsSource = listenerRows;
        StatisticsGrid.ItemsSource = statisticRows;
        InitializeOptions();
        LoadSettings();
        EnsureDefaultListener();
        ApplyLanguage();
        ApplyTheme();
        UpdateTitle();
        RefreshStatisticsView(null);
        UpdateActionStates();
        initializing = false;
        AppendLog("Broker tool is ready. Enter license and listeners, then start.");
    }

    // Stop the running broker and persist settings when the window closes.
    protected override void OnClosed(EventArgs e)
    {
        StopBroker(false);
        SaveSettings();
        base.OnClosed(e);
    }

    // Picks safe defaults for the two option controls not covered by LoadSettings' healing;
    // runs before settings are restored so stored values have somewhere valid to land.
    private void InitializeOptions()
    {
        SelectMaxLogLines(DefaultMaxLogLines);
        SelectDiagnosticLevel(PlccomMqttDiagnosticLevel.Info.ToString());
    }

    // Selects the given level in the footer combo, falling back to Info for a missing or
    // unknown value so the selector is never left blank.
    private void SelectDiagnosticLevel(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Enum.TryParse(value, out PlccomMqttDiagnosticLevel level) || !Enum.IsDefined(typeof(PlccomMqttDiagnosticLevel), level))
        {
            level = PlccomMqttDiagnosticLevel.Info;
        }

        DiagnosticLevelBox.SelectedValue = level.ToString();
    }

    // Reads the selected level, self-healing back to Info if the selection is invalid.
    private PlccomMqttDiagnosticLevel SelectedDiagnosticLevel()
    {
        string value = Convert.ToString(DiagnosticLevelBox.SelectedValue, CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(value) || !Enum.TryParse(value, out PlccomMqttDiagnosticLevel level) || !Enum.IsDefined(typeof(PlccomMqttDiagnosticLevel), level))
        {
            SelectDiagnosticLevel(PlccomMqttDiagnosticLevel.Info.ToString());
            return PlccomMqttDiagnosticLevel.Info;
        }

        return level;
    }

    // Translates the visible level names to the UI language while keeping their stable Tag
    // values, so the value we read back never depends on the language.
    private void UpdateDiagnosticLevelItems()
    {
        SetDiagnosticLevelItemText(PlccomMqttDiagnosticLevel.Off, Text("Off", "Aus"));
        SetDiagnosticLevelItemText(PlccomMqttDiagnosticLevel.Debug, Text("Debug", "Debug"));
        SetDiagnosticLevelItemText(PlccomMqttDiagnosticLevel.Info, Text("Info", "Info"));
        SetDiagnosticLevelItemText(PlccomMqttDiagnosticLevel.Warning, Text("Warning", "Warnung"));
        SetDiagnosticLevelItemText(PlccomMqttDiagnosticLevel.Error, Text("Error", "Fehler"));
        SetDiagnosticLevelItemText(PlccomMqttDiagnosticLevel.Fatal, Text("Fatal", "Fatal"));
    }

    // Finds the combo item whose Tag matches the level and sets its displayed content.
    private void SetDiagnosticLevelItemText(PlccomMqttDiagnosticLevel level, string text)
    {
        foreach (ComboBoxItem item in DiagnosticLevelBox.Items)
        {
            if (string.Equals(Convert.ToString(item.Tag, CultureInfo.InvariantCulture), level.ToString(), StringComparison.Ordinal))
            {
                item.Content = text;
                return;
            }
        }
    }

    // Restores the last session, healing out-of-range numbers to their defaults. Listeners
    // are rebuilt from stored settings; a per-listener certificate password falls back to
    // the older single "CertificatePassword" field so settings from earlier builds still load.
    private void LoadSettings()
    {
        BrokerToolSettings settings = ReadSettings();
        if (settings != null)
        {
            german = settings.German;
            dark = settings.Dark;
            LicenseUserBox.Text = settings.LicenseUser ?? string.Empty;
            LicenseSerialBox.Text = settings.LicenseSerial ?? string.Empty;
            string legacyCertificatePassword = UnprotectSetting(settings.CertificatePasswordProtected);
            AccessUsersBox.Text = UnprotectSetting(settings.AccessUsersProtected);
            MaxConnectionsBox.Text = settings.MaxConnections <= 0 ? "128" : settings.MaxConnections.ToString(CultureInfo.InvariantCulture);
            SocketReadTimeoutBox.Text = settings.SocketReadTimeoutMillis < 0 ? "500" : settings.SocketReadTimeoutMillis.ToString(CultureInfo.InvariantCulture);
            SelectDiagnosticLevel(settings.DiagnosticLevel);
            SelectMaxLogLines(settings.MaxLogLines <= 0 ? DefaultMaxLogLines : settings.MaxLogLines);
            BlockedTopicPrefixBox.Text = settings.BlockedTopicPrefix ?? string.Empty;
            RequireUserNameBox.IsChecked = settings.RequireUserName;
            RequireUserCertificateBox.IsChecked = settings.RequireUserCertificate;

            if (settings.Listeners != null)
            {
                foreach (ListenerSettings listener in settings.Listeners)
                {
                    string listenerCertificatePassword = string.IsNullOrWhiteSpace(listener.CertificatePasswordProtected)
                        ? legacyCertificatePassword
                        : UnprotectSetting(listener.CertificatePasswordProtected);
                    ListenerRow row = ListenerRow.FromSettings(listener, DefaultCertificateDisplay(), settings.ClientCertificateMode, listenerCertificatePassword);
                    if (row != null && !listenerRows.Any(existing => SameName(existing.Name, row.Name)))
                    {
                        listenerRows.Add(row);
                    }
                }
            }
        }

    }


    // Snapshots the whole form into the settings record and writes it as pretty JSON.
    // Secrets (access users) are DPAPI-protected; a failed write is logged, never fatal.
    private void SaveSettings()
    {
        // Never persist while the window is still constructing: control events (e.g. combo
        // selection) can fire before LoadSettings has restored the real values, and saving
        // here would overwrite the stored settings with defaults.
        if (initializing)
        {
            return;
        }

        try
        {
            BrokerToolSettings settings = new BrokerToolSettings
            {
                German = german,
                Dark = dark,
                LicenseUser = LicenseUserBox.Text,
                LicenseSerial = LicenseSerialBox.Text,
                MaxConnections = ParseIntOrDefault(MaxConnectionsBox.Text, 128),
                SocketReadTimeoutMillis = ParseIntOrDefault(SocketReadTimeoutBox.Text, 500),
                DiagnosticLevel = SelectedDiagnosticLevel().ToString(),
                MaxLogLines = SelectedMaxLogLines(),
                RequireUserName = RequireUserNameBox.IsChecked == true,
                // Only validate passwords when a user name is required AND we actually have
                // a user=password list to check against - otherwise password checking is off.
                ValidateUserPassword = RequireUserNameBox.IsChecked == true && HasConfiguredAccessUsers(),
                RequireUserCertificate = RequireUserCertificateBox.IsChecked == true,
                AccessUsersProtected = ProtectSetting(AccessUsersBox.Text),
                BlockedTopicPrefix = BlockedTopicPrefixBox.Text,
                Listeners = listenerRows.Select(row => row.ToSettings(ProtectSetting)).ToList()
            };

            string path = SettingsFilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            AppendLog("SETTINGS save failed: " + FormatExceptionChain(ex));
        }
    }

    // Reads the settings file, or returns null when it is missing or unreadable, so a
    // corrupt file is treated like a first run instead of blocking startup.
    private static BrokerToolSettings ReadSettings()
    {
        try
        {
            string path = SettingsFilePath();
            return File.Exists(path)
                ? JsonSerializer.Deserialize<BrokerToolSettings>(File.ReadAllText(path, Encoding.UTF8))
                : null;
        }
        catch
        {
            return null;
        }
    }

    // The four "+ TCP/TLS/WS/WSS" buttons each add a new listener of that transport.
    private void AddTcpButton_Click(object sender, RoutedEventArgs e)
    {
        AddListener(ListenerTransport.Tcp);
    }

    private void AddTlsButton_Click(object sender, RoutedEventArgs e)
    {
        AddListener(ListenerTransport.Tls);
    }

    private void AddWsButton_Click(object sender, RoutedEventArgs e)
    {
        AddListener(ListenerTransport.WebSocket);
    }

    private void AddWssButton_Click(object sender, RoutedEventArgs e)
    {
        AddListener(ListenerTransport.SecureWebSocket);
    }

    // Edit button and row double-click both open the editor for the selected listener.
    private void EditListenerButton_Click(object sender, RoutedEventArgs e)
    {
        EditSelectedListener();
    }

    private void ListenerGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        EditSelectedListener();
    }

    private void ListenerGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Enable/disable the Edit button as the listener selection changes.
        UpdateActionStates();
    }

    private void RemoveListenerButton_Click(object sender, RoutedEventArgs e)
    {
        if (broker != null && broker.IsRunning)
        {
            AppendLog("Stop the broker before changing listeners.");
            return;
        }


        if (sender is Button button && button.DataContext is ListenerRow row)
        {
            listenerRows.Remove(row);
            SaveSettings();
            // Re-evaluate button states so Start disables once the last listener is gone.
            UpdateActionStates();
        }
    }

    // Creates a listener pre-filled with sensible defaults for its transport, opens the
    // editor, and only commits it to the grid if the operator accepts. Listeners cannot be
    // changed while the broker runs, because they are baked into the options at start time.
    private void AddListener(ListenerTransport transport)
    {
        if (broker != null && broker.IsRunning)
        {
            AppendLog("Stop the broker before changing listeners.");
            return;
        }

        ListenerRow row = ListenerRow.Create(
            transport,
            UniqueListenerName(DefaultNamePrefix(transport)),
            "127.0.0.1",
            DefaultPort(transport),
            null,
            DefaultCertificateDisplay(),
            "NONE",
            string.Empty);
        if (ShowListenerEditor(row, -1))
        {
            listenerRows.Add(row);
            ListenerGrid.SelectedItem = row;
            SaveSettings();
            // Re-evaluate button states so Start enables once a listener exists.
            UpdateActionStates();
        }
    }

    private void EnsureDefaultListener()
    {
        // A broker with no listeners cannot start; seed a plain TCP listener so a fresh or
        // reset configuration is immediately usable. The user can edit or remove it later.
        if (listenerRows.Count > 0)
        {
            return;
        }

        ListenerRow row = ListenerRow.Create(
            ListenerTransport.Tcp,
            UniqueListenerName(DefaultNamePrefix(ListenerTransport.Tcp)),
            "127.0.0.1",
            DefaultPort(ListenerTransport.Tcp),
            null,
            DefaultCertificateDisplay(),
            "NONE",
            string.Empty);
        listenerRows.Add(row);
    }

    private void EditSelectedListener()
    {
        if (broker != null && broker.IsRunning)
        {
            AppendLog("Stop the broker before changing listeners.");
            return;
        }

        ListenerRow selected = ListenerGrid.SelectedItem as ListenerRow;
        if (selected == null)
        {
            return;
        }

        // Edit a clone, so cancelling the dialog leaves the original row untouched; only a
        // confirmed edit replaces it in the grid.
        int index = listenerRows.IndexOf(selected);
        ListenerRow editable = selected.Clone(DefaultCertificateDisplay());
        if (ShowListenerEditor(editable, index))
        {
            listenerRows[index] = editable;
            ListenerGrid.SelectedItem = editable;
            SaveSettings();
            UpdateActionStates();
        }
    }

    // Opens the modal listener editor for a row, passing the available certificate aliases
    // and a name-uniqueness check bound to the row being edited (editIndex, -1 when adding).
    private bool ShowListenerEditor(ListenerRow row, int editIndex)
    {
        ListenerEditorDialog dialog = new ListenerEditorDialog(
            this,
            row,
            LoadOwnCertificateAliases(),
            DefaultCertificateDisplay(),
            german,
            name => IsUniqueListenerName(name, editIndex));
        return dialog.ShowDialog() == true;
    }

    // True when the access-users box holds at least one real "user=password" line, ignoring
    // blank lines and "#" comments. Used to decide whether password validation is meaningful.
    private bool HasConfiguredAccessUsers()
    {
        if (string.IsNullOrWhiteSpace(AccessUsersBox.Text))
        {
            return false;
        }

        string[] lines = AccessUsersBox.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // The validator is attached only when at least one access rule is configured (thin
    // wrapper kept for a readable call site at broker start).
    private bool IsAccessValidatorEnabled()
    {
        return HasConfiguredAccessRules();
    }

    // The access validator is only attached when at least one rule is in force (require
    // user name, require client certificate, or a blocked topic prefix). With no rules the
    // broker stays fully anonymous, which keeps the default experience simple.
    private bool HasConfiguredAccessRules()
    {
        return RequireUserNameBox.IsChecked == true
            || RequireUserCertificateBox.IsChecked == true
            || !string.IsNullOrWhiteSpace(BlockedTopicPrefixBox.Text);
    }

    // Builds broker options from the form and starts the runtime on a background thread
    // (Start binds sockets and can block). operationInProgress guards against double
    // clicks, and any failure rolls back via StopBroker so we never leak a half-started
    // broker. The access validator is only wired up when rules are actually configured.
    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (operationInProgress || broker != null && broker.IsRunning)
        {
            return;
        }

        operationInProgress = true;
        UpdateActionStates();
        try
        {
            SaveSettings();
            brokerPkiStore.EnsureDirectories();
            IReadOnlyList<PlccomMqttBrokerListenerOptions> listeners = BuildListenerOptions();
            bool accessValidatorEnabled = IsAccessValidatorEnabled();
            bool validateUserPassword = RequireUserNameBox.IsChecked == true && HasConfiguredAccessUsers();
            IReadOnlyDictionary<string, byte[]> accessUsers = validateUserPassword
                ? ParseAccessUsers(AccessUsersBox.Text)
                : new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (validateUserPassword && accessUsers.Count == 0)
            {
                throw new InvalidOperationException("At least one access user must be configured when user/password validation is enabled.");
            }
            SampleAccessValidator validator = accessValidatorEnabled
                ? new SampleAccessValidator(
                    RequireUserNameBox.IsChecked == true,
                    validateUserPassword,
                    RequireUserCertificateBox.IsChecked == true,
                    BlockedTopicPrefixBox.Text,
                    accessUsers,
                    AppendLog)
                : null;

            PlccomMqttBrokerBuilder builder = new PlccomMqttBrokerBuilder()
                // License from the license bar; the SDK enforces it in Build()/Start() and
                // rejects an invalid or expired key with a PlccomMqttBrokerLicenseException.
                // Two empty fields are not an absence but a deliberate request for evaluation
                // mode, which runs for 15 minutes during a debug session.
                .WithLicense(LicenseUserBox.Text ?? string.Empty, LicenseSerialBox.Text ?? string.Empty)
                .WithListeners(listeners)
                .WithMaxConnections(ParseNumber(MaxConnectionsBox.Text, "Max. connections", 1, 100000))
                .WithSocketReadTimeoutMillis(ParseNumber(SocketReadTimeoutBox.Text, "Socket read timeout", 0, 600000))
                .WithDiagnosticLevel(SelectedDiagnosticLevel())
                .WithDiagnosticListener(new UiDiagnosticListener(AppendDiagnostic));
            if (accessValidatorEnabled)
            {
                AppendLog("Access validator enabled. requireUserName=" + (RequireUserNameBox.IsChecked == true).ToString()
                    + ", validateConfiguredUsers=" + validateUserPassword.ToString()
                    + ", configuredUsers=" + accessUsers.Count.ToString(CultureInfo.InvariantCulture)
                    + ", requireClientCertificate=" + (RequireUserCertificateBox.IsChecked == true).ToString()
                    + ", blockedTopicPrefix=" + (string.IsNullOrWhiteSpace(BlockedTopicPrefixBox.Text) ? "none" : BlockedTopicPrefixBox.Text.Trim()));
                builder.WithAccessValidator(validator);
            }
            else
            {
                AppendLog("Access validator disabled. Anonymous clients are allowed.");
            }

            // Build synchronously on the UI thread so the license gate throws here, inside
            // this try (exactly like the client's BuildClient). Only the blocking listener
            // bind runs off-thread, so a bad license never surfaces as an unobserved
            // background-thread exception - it is caught and logged just like the client.
            PlccomMqttBroker startedBroker = builder.Build();
            try
            {
                await System.Threading.Tasks.Task.Run(() => startedBroker.Start());
            }
            catch
            {
                startedBroker.Dispose();
                throw;
            }

            broker = startedBroker;
            MqttBrokerAdminSnapshot snapshot = broker.Admin.Snapshot();
            AppendLog("Broker started. Bound ports: [" + string.Join(", ", snapshot.BoundPorts) + "]");
            foreach (ListenerRow row in listenerRows)
            {
                AppendLog("Listener " + row.Name + ": " + row.Endpoint + ", certificate=" + row.CertificateDisplay);
            }

            RefreshStatisticsView(snapshot);
            SetStatus(Text("Running", "Laeuft"), true);
        }
        catch (Exception ex)
        {
            AppendLog("START failed: " + FormatExceptionChain(ex));
            StopBroker(false);
            SetStatus(Text("Start failed", "Start fehlgeschlagen"), false);
        }
        finally
        {
            operationInProgress = false;
            UpdateActionStates();
        }
    }

    // Stop button: stop the broker and log it.
    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopBroker(true);
    }

    // Stops and disposes the running broker. Shared by the Stop button (log=true) and by
    // window close / start-failure rollback (log=false). Errors are logged, never thrown,
    // so shutdown always completes.
    private void StopBroker(bool log)
    {
        if (operationInProgress)
        {
            return;
        }

        try
        {
            operationInProgress = true;
            if (broker != null)
            {
                if (broker.IsRunning)
                {
                    broker.Stop();
                }

                broker.Dispose();
                broker = null;
                if (log)
                {
                    AppendLog("Broker stopped.");
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog("STOP failed: " + FormatExceptionChain(ex));
        }
        finally
        {
            operationInProgress = false;
            RefreshStatisticsView(null);
            SetStatus(Text("Ready", "Bereit"), false);
            UpdateActionStates();
        }
    }

    // Maps each grid row to the matching SDK listener option. TLS and secure-WebSocket rows
    // additionally get a resolved server certificate and client-certificate mode.
    private IReadOnlyList<PlccomMqttBrokerListenerOptions> BuildListenerOptions()
    {
        List<PlccomMqttBrokerListenerOptions> listeners = new List<PlccomMqttBrokerListenerOptions>();
        foreach (ListenerRow row in listenerRows)
        {
            switch (row.Transport)
            {
                case ListenerTransport.Tcp:
                    listeners.Add(PlccomMqttBrokerListenerOptions.Tcp(row.Name, row.BindAddress, row.Port));
                    break;
                case ListenerTransport.Tls:
                    listeners.Add(PlccomMqttBrokerListenerOptions.Tls(row.Name, row.BindAddress, row.Port, CreateTlsOptions(row.CertificateAlias, row.CertificatePassword, EffectiveClientCertificateMode(row))));
                    break;
                case ListenerTransport.WebSocket:
                    listeners.Add(PlccomMqttBrokerListenerOptions.WebSocket(row.Name, row.BindAddress, row.Port));
                    break;
                case ListenerTransport.SecureWebSocket:
                    listeners.Add(PlccomMqttBrokerListenerOptions.SecureWebSocket(row.Name, row.BindAddress, row.Port, CreateTlsOptions(row.CertificateAlias, row.CertificatePassword, EffectiveClientCertificateMode(row))));
                    break;
                default:
                    throw new InvalidOperationException("Unsupported listener transport: " + row.Transport);
            }
        }

        return listeners;
    }

    // Resolves the server certificate for a TLS listener. When the row uses the default
    // alias, we load-or-create a self-signed identity and, if it no longer covers the
    // configured listener host names/IPs (SAN mismatch), regenerate it so TLS clients that
    // verify the host name still succeed. A custom alias is taken as-is from the PKI store.
    private PlccomMqttBrokerTlsOptions CreateTlsOptions(string certificateAlias, string certificatePassword, PlccomMqttBrokerClientCertificateMode clientCertificateMode)
    {
        bool defaultCertificate = string.IsNullOrWhiteSpace(certificateAlias);
        string alias = defaultCertificate ? DefaultOwnCertificateAlias : certificateAlias.Trim();
        IReadOnlyList<string> requiredDnsNames = ListenerDnsNames().ToList();
        IReadOnlyList<IPAddress> requiredIpAddresses = ListenerIpAddresses().ToList();
        PlccomMqttOwnCertificate ownCertificate = new PlccomMqttOwnCertificate(
            brokerPkiStore,
            alias,
            certificatePassword,
            3650,
            "Indi.An GmbH",
            requiredDnsNames,
            requiredIpAddresses);
        X509Certificate2 certificate = ownCertificate.LoadOrCreate();
        if (defaultCertificate && !CertificateMatchesListenerNames(certificate, requiredDnsNames, requiredIpAddresses))
        {
            AppendLog("Standard broker certificate does not match the configured listener host names; regenerating it.");
            certificate.Dispose();
            certificate = ownCertificate.Build(true);
        }

        PlccomMqttPkiOptions pkiOptions = PlccomMqttPkiOptions.CreateBuilder()
            .PkiStore(brokerPkiStore)
            .RequireRemoteCertificate(clientCertificateMode == PlccomMqttBrokerClientCertificateMode.Required)
            .Build();

        return PlccomMqttBrokerTlsOptions.CreateBuilder(certificate)
            .WithClientCertificateMode(clientCertificateMode)
            .WithPkiOptions(pkiOptions)
            .WithHandshakeTimeoutMillis(10000)
            .Build();
    }

    // Collects the DNS names the auto-generated server certificate should cover: always
    // localhost and this machine's names, plus any host-name (non-IP) listener bind address,
    // so the default certificate validates for the ways clients are likely to reach it.
    private IEnumerable<string> ListenerDnsNames()
    {
        SortedSet<string> values = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "localhost"
        };

        AddDnsName(values, Environment.MachineName);
        AddDnsName(values, Dns.GetHostName());

        foreach (ListenerRow listener in listenerRows)
        {
            string bindAddress = listener.BindAddress;
            if (!string.IsNullOrWhiteSpace(bindAddress)
                && !IPAddress.TryParse(bindAddress, out _)
                && !bindAddress.Equals("0.0.0.0", StringComparison.Ordinal)
                && !bindAddress.Equals("::", StringComparison.Ordinal)
                && !bindAddress.Equals("*", StringComparison.Ordinal))
            {
                AddDnsName(values, bindAddress);
            }
        }

        return values;
    }

    // Adds a trimmed, non-empty DNS name to the set (small helper for the SAN collectors).
    private static void AddDnsName(ISet<string> values, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            values.Add(value.Trim());
        }
    }
    // True only if the certificate's Subject Alternative Names cover every required DNS name
    // and IP address, so the default self-signed cert is regenerated when a new listener
    // host name would otherwise fail client host-name verification.
    private static bool CertificateMatchesListenerNames(X509Certificate2 certificate, IEnumerable<string> requiredDnsNames, IEnumerable<IPAddress> requiredIpAddresses)
    {
        if (certificate == null)
        {
            return false;
        }

        HashSet<string> certificateDnsNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> certificateIpAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ReadSubjectAlternativeNames(certificate, certificateDnsNames, certificateIpAddresses);

        foreach (string dnsName in requiredDnsNames ?? Enumerable.Empty<string>())
        {
            if (!string.IsNullOrWhiteSpace(dnsName) && !certificateDnsNames.Contains(dnsName.Trim()))
            {
                return false;
            }
        }

        foreach (IPAddress ipAddress in requiredIpAddresses ?? Enumerable.Empty<IPAddress>())
        {
            if (ipAddress != null && !certificateIpAddresses.Contains(ipAddress.ToString()))
            {
                return false;
            }
        }

        return true;
    }

    // Parses the certificate's Subject Alternative Name extension (OID 2.5.29.17) to pull
    // out its DNS names (context tag 2) and IP addresses (context tag 7). Used only to check
    // whether the default certificate already covers the configured listener names.
    private static void ReadSubjectAlternativeNames(X509Certificate2 certificate, ISet<string> dnsNames, ISet<string> ipAddresses)
    {
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension.Oid == null || !extension.Oid.Value.Equals("2.5.29.17", StringComparison.Ordinal))
            {
                continue;
            }

            AsnReader reader = new AsnReader(extension.RawData, AsnEncodingRules.DER);
            AsnReader sequence = reader.ReadSequence();
            while (sequence.HasData)
            {
                Asn1Tag tag = sequence.PeekTag();
                if (tag.TagClass == TagClass.ContextSpecific && tag.TagValue == 2)
                {
                    AddDnsName(dnsNames, sequence.ReadCharacterString(UniversalTagNumber.IA5String, tag));
                }
                else if (tag.TagClass == TagClass.ContextSpecific && tag.TagValue == 7)
                {
                    byte[] bytes = sequence.ReadOctetString(tag);
                    ipAddresses.Add(new IPAddress(bytes).ToString());
                }
                else
                {
                    sequence.ReadEncodedValue();
                }
            }
        }
    }
    // The IP addresses the auto-generated certificate should cover: always the loopback
    // pair, plus any listener bound to a literal IP, so a TLS client connecting by IP can
    // still verify the certificate.
    private IEnumerable<IPAddress> ListenerIpAddresses()
    {
        HashSet<string> values = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "127.0.0.1",
            "::1"
        };
        foreach (ListenerRow listener in listenerRows)
        {
            if (IPAddress.TryParse(listener.BindAddress, out IPAddress address))
            {
                values.Add(address.ToString());
            }
        }

        foreach (string value in values)
        {
            if (IPAddress.TryParse(value, out IPAddress address))
            {
                yield return address;
            }
        }
    }

    // Decides the client-certificate mode a secure listener actually runs with. A plain
    // (non-TLS) listener never asks for one. Otherwise the listener's own setting wins, but
    // the global "require user certificate" access rule upgrades a None listener to Optional
    // so the certificate is at least requested and available to the access validator.
    private PlccomMqttBrokerClientCertificateMode EffectiveClientCertificateMode(ListenerRow row)
    {
        if (row == null || !ListenerRow.IsSecureTransport(row.Transport))
        {
            return PlccomMqttBrokerClientCertificateMode.None;
        }

        PlccomMqttBrokerClientCertificateMode mode = ParseClientCertificateMode(row.ClientCertificateMode);
        if (RequireUserCertificateBox.IsChecked == true && mode == PlccomMqttBrokerClientCertificateMode.None)
        {
            return PlccomMqttBrokerClientCertificateMode.Optional;
        }

        return mode;
    }

    // Parses the stored client-certificate mode string ("REQUIRED"/"OPTIONAL"/anything else)
    // into the SDK enum, treating unknown values as None.
    private static PlccomMqttBrokerClientCertificateMode ParseClientCertificateMode(string value)
    {
        string normalized = ListenerRow.NormalizeClientCertificateMode(value);
        if (normalized.Equals("REQUIRED", StringComparison.OrdinalIgnoreCase))
        {
            return PlccomMqttBrokerClientCertificateMode.Required;
        }

        return normalized.Equals("OPTIONAL", StringComparison.OrdinalIgnoreCase)
            ? PlccomMqttBrokerClientCertificateMode.Optional
            : PlccomMqttBrokerClientCertificateMode.None;
    }

    // Pulls a fresh admin snapshot from the running broker (or shows the stopped view).
    private void RefreshStatisticsButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshStatisticsView(broker == null ? null : broker.Admin.Snapshot());
    }

    // Resets the broker's admin counters (accepted connections, publishes, ...) and shows
    // the refreshed snapshot. No-op with a friendly log line when the broker is stopped.
    private void ResetCountersButton_Click(object sender, RoutedEventArgs e)
    {
        if (broker == null)
        {
            AppendLog("No running broker to reset.");
            return;
        }

        broker.Admin.ResetCounters();
        AppendLog("Admin counters reset.");
        RefreshStatisticsView(broker.Admin.Snapshot());
    }

    // Fills the admin/statistics grid from a broker snapshot. A null snapshot means the
    // broker is stopped, so we show an all-zero "not running" view (bound ports still come
    // from the configured listeners) instead of a blank grid.
    private void RefreshStatisticsView(MqttBrokerAdminSnapshot snapshot)
    {
        statisticRows.Clear();
        if (snapshot == null)
        {
            AddStatistic("Running", "False");
            AddStatistic("Bound ports", string.Join(", ", listenerRows.Select(row => row.Port.ToString(CultureInfo.InvariantCulture))));
            AddStatistic("Active connections", "0");
            AddStatistic("Sessions", "0");
            AddStatistic("Active sessions", "0");
            AddStatistic("Subscriptions", "0");
            AddStatistic("Queued messages", "0");
            AddStatistic("Retained messages", "0");
            AddStatistic("Application listeners", "0");
            AddStatistic("Accepted connections", "0");
            AddStatistic("Received publishes", "0");
            AddStatistic("Application publishes", "0");
            AddStatistic("Retained snapshot entries", "0");
            AddStatistic("Session snapshot entries", "0");
            return;
        }

        MqttBrokerStatistics statistics = snapshot.Statistics;
        AddStatistic("Running", statistics.Running.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Bound ports", string.Join(", ", snapshot.BoundPorts));
        AddStatistic("Active connections", statistics.ActiveConnectionCount.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Sessions", statistics.SessionCount.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Active sessions", statistics.ActiveSessionCount.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Subscriptions", statistics.SubscriptionCount.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Queued messages", statistics.QueuedMessageCount.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Retained messages", statistics.RetainedMessageCount.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Application listeners", statistics.ApplicationListenerCount.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Accepted connections", snapshot.Counters.AcceptedConnections.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Received publishes", snapshot.Counters.ReceivedPublishes.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Application publishes", snapshot.Counters.ApplicationPublishes.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Retained snapshot entries", snapshot.RetainedMessages.Count.ToString(CultureInfo.InvariantCulture));
        AddStatistic("Session snapshot entries", snapshot.Sessions.Count.ToString(CultureInfo.InvariantCulture));
    }

    // Appends one name/value pair to the statistics grid.
    private void AddStatistic(string name, string value)
    {
        statisticRows.Add(new StatisticRow(name, value));
    }

    // Opens the certificate manager on the broker's PKI store, then refreshes the listener
    // certificate columns in case the operator changed the available certificates.
    private void CertificatesButton_Click(object sender, RoutedEventArgs e)
    {
        brokerPkiStore.EnsureDirectories();
        CertificateManagerWindow dialog = new CertificateManagerWindow(brokerPkiStore, german, dark);
        dialog.Owner = this;
        dialog.ShowDialog();
        RefreshCertificateDisplays();
    }

    // Opens the bundled offline help in the default browser for the current UI language;
    // a missing help file is logged, not fatal.
    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        string helpPath = Path.Combine(AppContext.BaseDirectory, "Help", german ? "de" : "en", "index.html");
        if (!File.Exists(helpPath))
        {
            AppendLog("Help not found: " + helpPath);
            return;
        }

        Process.Start(new ProcessStartInfo(helpPath) { UseShellExecute = true });
    }

    // Closes the window (which triggers OnClosed: stop broker + save settings).
    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    // Copies the selected log text, or the whole log when nothing is selected.
    private void CopyLogButton_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(string.IsNullOrEmpty(LogBox.SelectedText) ? LogBox.Text : LogBox.SelectedText);
    }

    // Saves the current log to a UTF-8 text file the operator chooses.
    private void SaveLogButton_Click(object sender, RoutedEventArgs e)
    {
        SaveFileDialog dialog = new SaveFileDialog
        {
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = "plccom-mqtt-broker-tool-log.txt"
        };
        if (dialog.ShowDialog(this) == true)
        {
            File.WriteAllText(dialog.FileName, LogBox.Text, Encoding.UTF8);
        }
    }

    // Clears the log (docked + detached viewer) and its line counter.
    private void ClearLogButton_Click(object sender, RoutedEventArgs e)
    {
        LogBox.Clear();
        logLineCount = 0;
        logWindow?.ClearText();
    }

    private void OpenLogWindowButton_Click(object sender, RoutedEventArgs e)
    {
        // A second click brings the existing window to the front instead of
        // opening a duplicate viewer.
        if (logWindow != null)
        {
            if (logWindow.WindowState == WindowState.Minimized)
            {
                logWindow.WindowState = WindowState.Normal;
            }

            logWindow.Activate();
            return;
        }

        logWindow = new LogWindow(this, LogBox.Text, german, dark);
        logWindow.Closed += (s, args) => logWindow = null;
        logWindow.Show();
    }

    // Toggles the UI language, re-applies it everywhere, and remembers the choice.
    private void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        german = !german;
        ApplyLanguage();
        SaveSettings();
    }

    // Toggles the light/dark theme, re-applies the palette, and remembers the choice.
    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        dark = !dark;
        ApplyTheme();
        SaveSettings();
    }

    // Re-labels every control for the current language via the Text(en, de) helper, the
    // same tiny two-language mechanism the client tool uses. Called at startup and on toggle.
    private void ApplyLanguage()
    {
            TitleText.Text = "PLCcom MQTT Broker Tool";
            SubtitleText.Text = Text(
                "Standalone test broker for listeners, TLS, access validation, administration and diagnostics",
                "Standalone-Testbroker fuer Listener, TLS, Zugriffskontrolle, Admin und Diagnose");
            LanguageButton.Content = german ? "EN" : "DE";
            ThemeButton.Content = dark ? Text("Light", "Hell") : Text("Dark", "Dunkel");
            CertificatesButton.Content = Text("Certificates", "Zertifikate");
            HelpButton.Content = Text("Help", "Hilfe");
            ExitButton.Content = Text("Exit", "Beenden");
            LicenseGroup.Header = Text("License", "Lizenz");
            ApplyLicenseState();
            LicenseUserLabel.Text = "User";
            LicenseSerialLabel.Text = "Serial";
            ListenerTab.Header = "Listener";
            AdminTab.Header = Text("Admin/Statistics", "Admin/Statistik");
            NetworkListenersGroup.Header = Text("Network listeners", "Netzwerk-Listener");
            TlsAccessGroup.Header = Text("TLS, client certificates and access", "TLS, Client-Zertifikate und Zugriff");
            AdminStatisticsGroup.Header = Text("Admin/Statistics", "Admin/Statistik");
            LogTitleText.Text = Text("Log output", "Logausgabe");
            AddTcpButton.Content = "TCP";
            AddTlsButton.Content = "TLS";
            AddWsButton.Content = "WS";
            AddWssButton.Content = "WSS";
            EditListenerButton.Content = Text("Edit", "Bearbeiten");
            MaxConnectionsLabel.Text = Text("Max. connections", "Max. Verbindungen");
            SocketReadTimeoutLabel.Text = "Socket Read Timeout (ms)";
            AccessValidatorTitle.Text = Text("Access validator", "Access-Validator");
            RequireUserNameBox.Content = Text("Require user name", "Benutzername verlangen");
            RequireUserCertificateBox.Content = Text("Require user certificate", "Benutzerzertifikat verlangen");
            AccessUsersLabel.Text = Text("Users (user=password, one per line)", "Benutzer (user=password, eine Zeile je Benutzer)");
            BlockedTopicPrefixLabel.Text = Text("Blocked topic prefix", "Blockierter Topic-Prefix");
            DiagnosticLevelLabel.Text = Text("Diagnostic level", "Diagnose-Level");
            MaxLinesLabel.Text = Text("Max. lines", "Max. Zeilen");
            UpdateDiagnosticLevelItems();
            StartButton.Content = Text("Start Broker", "Broker starten");
            StopButton.Content = Text("Stop Broker", "Broker stoppen");
            RefreshStatisticsButton.Content = Text("Refresh statistics", "Statistik aktualisieren");
            ResetCountersButton.Content = Text("Reset counters", "Counter zuruecksetzen");
            CopyLogButton.ToolTip = Text("Copy", "Kopieren");
            SaveLogButton.ToolTip = Text("Save", "Speichern");
            ClearLogButton.ToolTip = Text("Clear", "Leeren");
            OpenLogWindowButton.ToolTip = Text(
                "Opens the log output in an additional large window with live updates and a switchable auto-scroll.",
                "Oeffnet die Logausgabe zusaetzlich in einem grossen Fenster mit Live-Aktualisierung und abschaltbarem Auto-Scroll.");
            logWindow?.ApplyLanguage(german);
            ListenerGrid.Columns[0].Header = "Name";
            ListenerGrid.Columns[1].Header = "Endpoint";
            ListenerGrid.Columns[2].Header = Text("Certificate", "Zertifikat");
            ListenerGrid.Columns[3].Header = Text("Client certs", "Client-Zert.");
            StatisticsGrid.Columns[0].Header = "Name";
            StatisticsGrid.Columns[1].Header = "Value";
            PkiStoreText.Text = Text("Broker PKI store: ", "Broker-PKI-Speicher: ") + brokerPkiStore.BaseDirectory;
            SetStatus(broker != null && broker.IsRunning ? Text("Running", "Laeuft") : Text("Ready", "Bereit"), broker != null && broker.IsRunning);
            ApplyToolTips();
            RefreshCertificateDisplays();
    }

    // Builds the license hint with the "download page" words as a clickable link to the
    // localized PLCcom MQTT download page. Keeping the link on the existing words avoids
    // lengthening the sentence, so the hint does not wrap differently than before.
    private void ApplyLicenseHint()
    {
        string downloadUrl = german
            ? "https://www.indi-an.com/de/plccom/mqtt/mqtt-download/"
            : "https://www.indi-an.com/en/plccom/mqtt/mqtt-download/";
        string prefix = Text(
            "These details come from your license information. You can generate a free trial license on our ",
            "Diese Angaben stammen aus Ihren Lizenzinformationen. Eine kostenlose Testlizenz koennen Sie auf unserer ");
        string linkText = Text("download page", "Downloadseite");
        string suffix = Text(".", " erzeugen.");

        Hyperlink link = new Hyperlink(new Run(linkText)) { NavigateUri = new Uri(downloadUrl) };
        link.RequestNavigate += LicenseHint_RequestNavigate;
        // Follows the theme accent and recolours automatically on theme switch.
        link.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        link.ToolTip = downloadUrl;

        LicenseHintText.Inlines.Clear();
        LicenseHintText.Inlines.Add(new Run(prefix));
        LicenseHintText.Inlines.Add(link);
        LicenseHintText.Inlines.Add(new Run(suffix));
    }

    // Computed once per process: true when the SDK reports the license as already satisfied
    // without any key being entered. In that case the key input is not needed (shown disabled);
    // otherwise it stays enabled so a key can be entered.
    private static readonly bool licensedByEnvironment = IsLicensedWithoutKey();

    private static bool IsLicensedWithoutKey()
    {
        try
        {
            // Evaluated once at startup, before any key is entered, so it reflects whether the
            // runtime is already licensed without one. The tool only reads the SDK's public
            // license message and contains no further license logic.
            string message = PlccomMqttBrokerFactory.GetLicenceMessage();
            return message != null && message.StartsWith("License OK", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    // Adapts the license bar: the trial-license hint and an enabled input appear only when a key
    // is actually needed; when already licensed the input is shown disabled with a short note.
    private void ApplyLicenseState()
    {
        if (licensedByEnvironment)
        {
            // Already licensed without a key: keep the fields visible for context but disable
            // them, and replace the trial hint with a clear "no key required" note.
            LicenseUserBox.IsEnabled = false;
            LicenseSerialBox.IsEnabled = false;
            LicenseHintText.Inlines.Clear();
            LicenseHintText.Inlines.Add(new Run(Text(
                "Running this test broker does not require a license key entry.",
                "Für die Ausführung dieses Test-Brokers ist keine Lizenzschlüssel-Eingabe notwendig.")));
        }
        else
        {
            LicenseUserBox.IsEnabled = true;
            LicenseSerialBox.IsEnabled = true;
            ApplyLicenseHint();
        }
    }

    // Opens the download-page hyperlink from the license hint in the default browser.
    private void LicenseHint_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    // Assigns the (language-dependent) tooltips that explain the less obvious controls -
    // especially the access-validator options, where the exact behaviour is easy to get
    // wrong. Called from ApplyLanguage so the help text follows the UI language.
    private void ApplyToolTips()
    {
        ListenerGrid.ToolTip = Text(
            "Configured broker listeners. Endpoint and certificate are display columns; transport, bind address and port stay in the internal model.",
            "Konfigurierte Broker-Listener. Endpoint und Zertifikat sind Anzeige-Spalten; Transport, Bind-Adresse und Port bleiben im internen Modell.");
        RequireUserNameBox.ToolTip = Text(
            "When enabled, CONNECT is denied when no MQTT user name is supplied. If access users are configured below, the user/password pair is validated automatically; when disabled, the configured user list is ignored.",
            "Wenn aktiv, wird CONNECT ohne MQTT-Benutzernamen abgelehnt. Wenn unten Access-Benutzer konfiguriert sind, wird die Benutzer/Passwort-Kombination automatisch geprueft; wenn deaktiviert, wird die Benutzerliste ignoriert.");
        AccessUsersBox.ToolTip = Text(
            "Enter one access user per line as user=password. The list is validated only while Require user name is enabled. The list is stored encrypted in this Windows user profile and passwords are never logged.",
            "Tragen Sie je Zeile einen Access-Benutzer als user=password ein. Die Liste wird nur geprueft, wenn Benutzername verlangen aktiv ist. Die Liste wird in diesem Windows-Benutzerprofil verschluesselt gespeichert; Passwoerter werden nie geloggt.");
        RequireUserCertificateBox.ToolTip = Text(
            "When enabled, the access validator denies MQTT CONNECT without a TLS client certificate. TLS/WSS listeners that would otherwise use NONE request certificates as OPTIONAL so the validator can inspect them.",
            "Wenn aktiv, lehnt der Access-Validator MQTT CONNECT ohne TLS-Client-Zertifikat ab. TLS/WSS-Listener mit NONE fordern Zertifikate als OPTIONAL an, damit der Validator sie pruefen kann.");
        BlockedTopicPrefixBox.ToolTip = Text(
            "Publishes and subscriptions below this prefix are denied. Leave empty to disable this rule.",
            "Publish und Subscribe unter diesem Prefix werden abgelehnt. Leer lassen, um diese Regel zu deaktivieren.");
        DiagnosticLevelBox.ToolTip = Text(
            "Minimum diagnostic level shown in the log. Access-validator denials are Warning events; choose Warning or a more detailed level to see them.",
            "Mindestlevel fuer Diagnosemeldungen im Log. Ablehnungen des Access-Validators sind Warning-Ereignisse; waehlen Sie Warning oder ein detaillierteres Level, um sie zu sehen.");
    }

    // Palette values mirror the Java reference tool (Palette.dark()/light()): one
    // calm brand-aligned blue accent, neutral greys carry everything else. The log
    // surface intentionally stays dark in both themes.
    private void ApplyTheme()
    {
        if (dark)
        {
            SetBrush("WindowBrush", "#191E26");
            SetBrush("SurfaceBrush", "#222A35");
            SetBrush("SurfaceAltBrush", "#2B3440");
            SetBrush("InputBrush", "#2B3440");
            SetBrush("StrokeBrush", "#3A4452");
            SetBrush("TextBrush", "#E8ECF2");
            SetBrush("MutedTextBrush", "#97A3B2");
            SetBrush("AccentBrush", "#3D7FC4");
            SetBrush("AccentPressedBrush", "#2F6196");
            SetBrush("AccentTextBrush", "#FFFFFF");
            SetBrush("SecondaryBrush", "#2E3742");
            SetBrush("SecondaryBorderBrush", "#434E5C");
            SetBrush("SuccessBrush", "#4FB07C");
            SetBrush("WarningBrush", "#D8A441");
            SetBrush("DangerBrush", "#D86B5E");
            SetBrush("GridHeaderBrush", "#2B3440");
            SetBrush("AltRowBrush", "#252D38");
            SetBrush("GridLineBrush", "#333D49");
            SetBrush("LogBrush", "#12181F");
            SetBrush("LogTextBrush", "#E4EEF2");
        }
        else
        {
            SetBrush("WindowBrush", "#EDF1F5");
            SetBrush("SurfaceBrush", "#FFFFFF");
            SetBrush("SurfaceAltBrush", "#F4F7FA");
            SetBrush("InputBrush", "#FFFFFF");
            SetBrush("StrokeBrush", "#D4DCE4");
            SetBrush("TextBrush", "#1B2733");
            SetBrush("MutedTextBrush", "#66727F");
            SetBrush("AccentBrush", "#1F61A8");
            SetBrush("AccentPressedBrush", "#174B85");
            SetBrush("AccentTextBrush", "#FFFFFF");
            SetBrush("SecondaryBrush", "#EAEFF4");
            SetBrush("SecondaryBorderBrush", "#C3CDD7");
            SetBrush("SuccessBrush", "#2E8B57");
            SetBrush("WarningBrush", "#B7791F");
            SetBrush("DangerBrush", "#C44A3E");
            SetBrush("GridHeaderBrush", "#EAEFF4");
            SetBrush("AltRowBrush", "#F6F9FB");
            SetBrush("GridLineBrush", "#E2E8EE");
            SetBrush("LogBrush", "#FAFBFD");
            SetBrush("LogTextBrush", "#1B2733");
        }

        bool running = broker != null && broker.IsRunning;
        SetBrush("StatusDotBrush", running ? (dark ? "#4FB07C" : "#2E8B57") : (dark ? "#7E8E96" : "#95A1AC"));
        ThemeButton.Content = dark ? Text("Light", "Hell") : Text("Dark", "Dunkel");
        logWindow?.ApplyTheme(dark);
    }

    // Overwrites a named dynamic-resource brush; this is how ApplyTheme swaps the palette.
    private void SetBrush(string key, string hex)
    {
        Resources[key] = Brush(hex);
    }

    // Forces theme/language/tab for the offscreen --screenshot capture in App.
    internal void ApplyScreenshotState(bool useDark, bool useGerman, int tabIndex)
    {
        dark = useDark;
        german = useGerman;
        ApplyTheme();
        ApplyLanguage();
        if (tabIndex >= 0 && tabIndex < MainTabs.Items.Count)
        {
            MainTabs.SelectedIndex = tabIndex;
        }
    }

    // Puts the SDK broker assembly version into the title bar and footer, so screenshots and
    // bug reports always show which broker library build is in use.
    private void UpdateTitle()
    {
        string version = typeof(PlccomMqttBroker).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        Title = "PLCcom MQTT Broker Tool " + version;
        VersionText.Text = "PLCcom MQTT Broker Tool " + version;
    }

    // Sets the header status text and colours the status dot (green running, grey stopped).
    private void SetStatus(string value, bool running)
    {
        StatusText.Text = value;
        SetBrush("StatusDotBrush", running ? (dark ? "#4FB07C" : "#2E8B57") : (dark ? "#7E8E96" : "#95A1AC"));
    }

    // Central button-enabling logic, called after every state change. Listeners may only be
    // edited while stopped and idle; Start additionally needs at least one listener; and
    // everything is frozen while an async start/stop is in flight (operationInProgress).
    private void UpdateActionStates()
    {
        bool running = broker != null && broker.IsRunning;
        bool editable = !running && !operationInProgress;
        StartButton.IsEnabled = editable && listenerRows.Count > 0;
        StopButton.IsEnabled = running && !operationInProgress;
        AddTcpButton.IsEnabled = editable;
        AddTlsButton.IsEnabled = editable;
        AddWsButton.IsEnabled = editable;
        AddWssButton.IsEnabled = editable;
        EditListenerButton.IsEnabled = editable && ListenerGrid.SelectedItem != null;
        ListenerGrid.IsEnabled = !operationInProgress;
        ResetCountersButton.IsEnabled = running;
        RefreshStatisticsButton.IsEnabled = !operationInProgress;
    }

    // Receives every SDK diagnostic (via UiDiagnosticListener) and renders it as one log
    // line with its structured context flattened out - the broker's window into what the
    // runtime is doing per connection/topic.
    private void AppendDiagnostic(PlccomMqttDiagnosticEvent diagnosticEvent)
    {
        AppendLog(diagnosticEvent.Severity, "DIAG " + diagnosticEvent.Severity + " " + diagnosticEvent.Code + " " + diagnosticEvent.Message + FormatDiagnosticContext(diagnosticEvent));
        HandleLicenseDiagnostic(diagnosticEvent);
    }

    // When the SDK ends operation itself (the evaluation window or an expiring license runs
    // out), it stops the broker from inside - no button was pressed, so without this the
    // header would keep showing "Running". The code fires only on that path; the Stop button
    // never emits it, so the normal flow cannot double up here. The event arrives on an SDK
    // worker thread, hence the marshalling; on the UI thread the window is brought into the
    // same state the Stop button leaves behind.
    private void HandleLicenseDiagnostic(PlccomMqttDiagnosticEvent diagnosticEvent)
    {
        if (diagnosticEvent.Code != "BROKER_LICENSE_STOPPED")
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (broker == null)
            {
                return;
            }

            try
            {
                broker.Dispose();
            }
            catch (Exception ex)
            {
                AppendLog("STOP failed: " + FormatExceptionChain(ex));
            }

            broker = null;
            RefreshStatisticsView(null);
            SetStatus(Text("Stopped", "Gestoppt"), false);
            UpdateActionStates();
        });
    }

    // Flattens the diagnostic's optional context fields into a compact "[key=value, ...]"
    // suffix, skipping empty values so the log stays readable.
    private static string FormatDiagnosticContext(PlccomMqttDiagnosticEvent diagnosticEvent)
    {
        List<string> fields = new List<string>();
        AddField(fields, "clientId", diagnosticEvent.ClientId);
        AddField(fields, "topic", diagnosticEvent.TopicName);
        AddField(fields, "remote", diagnosticEvent.RemoteAddress);
        AddField(fields, "operation", diagnosticEvent.Operation);
        AddField(fields, "protocol", diagnosticEvent.ProtocolVersion);
        if (diagnosticEvent.MqttReasonCode.HasValue)
        {
            fields.Add("reasonCode=" + diagnosticEvent.MqttReasonCode.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (diagnosticEvent.Retryable)
        {
            fields.Add("retryable=True");
        }

        if (diagnosticEvent.Fatal)
        {
            fields.Add("fatal=True");
        }

        if (diagnosticEvent.Cause != null)
        {
            fields.Add("cause=" + diagnosticEvent.Cause.GetType().Name + ": " + diagnosticEvent.Cause.Message);
        }

        return fields.Count == 0 ? string.Empty : " [" + string.Join(", ", fields) + "]";
    }

    // Appends a "name=value" entry only when the value is non-empty, keeping the flattened
    // diagnostic context free of blank fields.
    private static void AddField(List<string> fields, string name, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            fields.Add(name + "=" + value);
        }
    }

    // Convenience overload: guess a severity from the wording (see InferLogSeverity).
    private void AppendLog(string line)
    {
        AppendLog(InferLogSeverity(line), line);
    }

    // The single funnel for the log: applies the level filter, timestamps the line, writes
    // it to both the docked log and the detached viewer, and always marshals to the UI
    // thread since callers may be on SDK worker threads.
    private void AppendLog(PlccomMqttDiagnosticSeverity severity, string line)
    {
        if (!ShouldLog(severity))
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            string entry = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line + Environment.NewLine;
            LogBox.AppendText(entry);
            logWindow?.AppendLine(entry);
            logLineCount++;
            TrimLogIfNeeded();
            LogBox.ScrollToEnd();
        });
    }

    // Keeps the log within the configured maximum. Trimming is bundled: it only runs
    // once the overshoot reaches a batch, then drops the oldest lines in one cut, so we
    // never rebuild the whole document per appended line.
    private void TrimLogIfNeeded()
    {
        if (logLineCount <= maxLogLines + LogTrimBatch)
        {
            return;
        }

        TrimLogToMaximum();
    }

    // Drops the oldest lines until the log is back within maxLogLines: it finds the cut point
    // by counting newlines, removes that prefix in one substring, and hands the same cut to
    // the detached viewer so both stay identical.
    private void TrimLogToMaximum()
    {
        if (logLineCount <= maxLogLines)
        {
            return;
        }

        int linesToRemove = logLineCount - maxLogLines;
        string text = LogBox.Text;
        int cut = 0;
        int removed = 0;
        while (removed < linesToRemove)
        {
            int newlineIndex = text.IndexOf('\n', cut);
            if (newlineIndex < 0)
            {
                cut = text.Length;
                removed = linesToRemove;
                break;
            }

            cut = newlineIndex + 1;
            removed++;
        }

        LogBox.Text = text.Substring(cut);
        logLineCount -= removed;
        LogBox.ScrollToEnd();
        // The detached viewer drops the same leading characters (or rebuilds from
        // the docked content on mismatch), so both views show the same lines.
        logWindow?.RemoveLeadingCharacters(cut, LogBox.Text);
    }

    private void MaxLinesBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Ignore the selection changes raised while the window is still initializing;
        // maxLogLines is already set by SelectMaxLogLines and persisting here would
        // overwrite the stored settings with defaults before LoadSettings has run.
        if (initializing)
        {
            return;
        }

        int selected = SelectedMaxLogLines();
        bool shrinking = selected < maxLogLines;
        maxLogLines = selected;
        // Shrinking applies immediately; growing takes effect for new lines.
        if (shrinking)
        {
            TrimLogToMaximum();
        }

        SaveSettings();
    }

    private void DiagnosticLevelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selection changes during window construction must not touch settings or broker.
        if (initializing)
        {
            return;
        }

        // Push the new level to the running broker immediately; when stopped the value
        // is simply picked up by the next start through the options builder.
        broker?.SetDiagnosticLevel(SelectedDiagnosticLevel());
        SaveSettings();
    }

    // Reads the "Max. lines" combo (its item Tag), defaulting when missing or not positive.
    private int SelectedMaxLogLines()
    {
        string value = Convert.ToString((MaxLinesBox.SelectedItem as ComboBoxItem)?.Tag, CultureInfo.InvariantCulture);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0 ? parsed : DefaultMaxLogLines;
    }

    // Selects the combo entry for the given cap, falling back to the default entry when the
    // stored value is not one of the offered choices.
    private void SelectMaxLogLines(int value)
    {
        foreach (ComboBoxItem item in MaxLinesBox.Items)
        {
            if (Convert.ToString(item.Tag, CultureInfo.InvariantCulture) == value.ToString(CultureInfo.InvariantCulture))
            {
                MaxLinesBox.SelectedItem = item;
                maxLogLines = value;
                return;
            }
        }

        // Unknown stored value falls back to the default entry.
        maxLogLines = DefaultMaxLogLines;
        foreach (ComboBoxItem item in MaxLinesBox.Items)
        {
            if (Convert.ToString(item.Tag, CultureInfo.InvariantCulture) == DefaultMaxLogLines.ToString(CultureInfo.InvariantCulture))
            {
                MaxLinesBox.SelectedItem = item;
                return;
            }
        }
    }

    // Decides whether a line of the given severity passes the log's current level filter,
    // mirroring the SDK dispatcher's gating so the docked log and the SDK agree on levels.
    private bool ShouldLog(PlccomMqttDiagnosticSeverity severity)
    {
        switch (CurrentDiagnosticLevel())
        {
            case PlccomMqttDiagnosticLevel.Off:
                return false;
            case PlccomMqttDiagnosticLevel.Debug:
                return true;
            case PlccomMqttDiagnosticLevel.Info:
                return severity != PlccomMqttDiagnosticSeverity.Debug;
            case PlccomMqttDiagnosticLevel.Warning:
                return severity == PlccomMqttDiagnosticSeverity.Warning
                    || severity == PlccomMqttDiagnosticSeverity.Error
                    || severity == PlccomMqttDiagnosticSeverity.Fatal;
            case PlccomMqttDiagnosticLevel.Error:
                return severity == PlccomMqttDiagnosticSeverity.Error
                    || severity == PlccomMqttDiagnosticSeverity.Fatal;
            case PlccomMqttDiagnosticLevel.Fatal:
                return severity == PlccomMqttDiagnosticSeverity.Fatal;
            default:
                return severity != PlccomMqttDiagnosticSeverity.Debug;
        }
    }

    // Reads the selected level safely from any thread: the combo may only be touched on the
    // UI thread, so a background caller (e.g. a diagnostic listener) is marshalled there.
    private PlccomMqttDiagnosticLevel CurrentDiagnosticLevel()
    {
        return Dispatcher.CheckAccess()
            ? SelectedDiagnosticLevel()
            : Dispatcher.Invoke(SelectedDiagnosticLevel);
    }

    // Best-effort severity for plain-text log lines: keys off the "DEBUG " prefix, a few
    // tell-tale words, and "ACCESS DENY" so those lines land in the right level bucket.
    private static PlccomMqttDiagnosticSeverity InferLogSeverity(string line)
    {
        string text = line ?? string.Empty;
        if (text.StartsWith("DEBUG ", StringComparison.OrdinalIgnoreCase))
        {
            return PlccomMqttDiagnosticSeverity.Debug;
        }

        if (Contains(text, "fatal"))
        {
            return PlccomMqttDiagnosticSeverity.Fatal;
        }

        if (Contains(text, "failed") || Contains(text, "exception") || Contains(text, "error"))
        {
            return PlccomMqttDiagnosticSeverity.Error;
        }

        if (text.StartsWith("ACCESS DENY", StringComparison.OrdinalIgnoreCase)
            || Contains(text, "not found")
            || Contains(text, "no running")
            || Contains(text, "stop the broker"))
        {
            return PlccomMqttDiagnosticSeverity.Warning;
        }

        return PlccomMqttDiagnosticSeverity.Info;
    }

    // Case-insensitive substring test, used by the severity guesser.
    private static bool Contains(string text, string value)
    {
        return text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Re-applies the localized "Default"/"Standard" caption to each listener's certificate
    // column after a language switch (the rows store the text so the grid stays in sync).
    private void RefreshCertificateDisplays()
    {
        string defaultText = DefaultCertificateDisplay();
        foreach (ListenerRow row in listenerRows)
        {
            row.DefaultCertificateText = defaultText;
        }
    }

    // Produces a listener name not yet in use, e.g. "TCP 1", "TCP 2", ... - so adding a
    // listener never collides with an existing name.
    private string UniqueListenerName(string prefix)
    {
        for (int index = 1; index < 10000; index++)
        {
            string candidate = prefix + " " + index.ToString(CultureInfo.InvariantCulture);
            if (IsUniqueListenerName(candidate, -1))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Cannot create a unique listener name.");
    }

    // True if the name is non-empty and used by no other listener. editIndex is the row
    // being edited (excluded from the clash check), or -1 when adding a brand-new listener.
    private bool IsUniqueListenerName(string value, int editIndex)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        for (int index = 0; index < listenerRows.Count; index++)
        {
            if (index != editIndex && SameName(listenerRows[index].Name, value))
            {
                return false;
            }
        }

        return true;
    }

    // Lists the aliases of the broker's own certificates for the listener editor's picker,
    // always including the built-in default alias so a fresh install already has one choice.
    private IReadOnlyList<string> LoadOwnCertificateAliases()
    {
        brokerPkiStore.EnsureDirectories();
        SortedSet<string> aliases = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            DefaultOwnCertificateAlias
        };
        AddAliases(aliases, brokerPkiStore.OwnCertsDirectory);
        AddAliases(aliases, brokerPkiStore.OwnPrivateDirectory);
        return aliases.ToList();
    }

    // Adds the base name of every certificate/key file in a directory to the alias set
    // (the alias is the file name without extension, per the PKI store convention).
    private static void AddAliases(ISet<string> aliases, string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (string path in Directory.GetFiles(directory))
        {
            string extension = Path.GetExtension(path);
            if (extension.Equals(".der", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".cer", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".cert", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".crt", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".pem", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".p12", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".pfx", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".key", StringComparison.OrdinalIgnoreCase))
            {
                string alias = Path.GetFileNameWithoutExtension(path);
                if (!string.IsNullOrWhiteSpace(alias))
                {
                    aliases.Add(alias);
                }
            }
        }
    }

    // Localized label shown in the grid for a listener that uses the built-in default cert.
    private string DefaultCertificateDisplay()
    {
        return Text("Default", "Standard");
    }

    // German/English string picker - the tool's whole localisation mechanism.
    private string Text(string en, string de)
    {
        return german ? de : en;
    }

    // Conventional default port for a new listener of each transport (1883 tcp, 8883 tls,
    // 8080 ws, 8443 wss - the ws/wss defaults avoid clashing with a local web server).
    private static int DefaultPort(ListenerTransport transport)
    {
        switch (transport)
        {
            case ListenerTransport.Tls:
                return 8883;
            case ListenerTransport.WebSocket:
                return 8080;
            case ListenerTransport.SecureWebSocket:
                return 8443;
            default:
                return 1883;
        }
    }

    // The name prefix used when auto-naming a new listener of each transport.
    private static string DefaultNamePrefix(ListenerTransport transport)
    {
        switch (transport)
        {
            case ListenerTransport.Tls:
                return "TLS";
            case ListenerTransport.WebSocket:
                return "WS";
            case ListenerTransport.SecureWebSocket:
                return "WSS";
            default:
                return "TCP";
        }
    }

    // Strict parse for values that must be valid before the broker starts: an out-of-range
    // or non-numeric value throws a clear "<name> must be an integer between min and max"
    // error, which the Start handler surfaces to the operator.
    private static int ParseNumber(string value, string name, int min, int max)
    {
        if (!int.TryParse((value ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
            || parsed < min
            || parsed > max)
        {
            throw new InvalidOperationException(name + " must be an integer between " + min + " and " + max + ".");
        }

        return parsed;
    }

    // Lenient parse for places that just want a value or a fallback (no error, e.g. settings save).
    private static int ParseIntOrDefault(string value, int defaultValue)
    {
        return int.TryParse((value ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : defaultValue;
    }

    // Case-insensitive, whitespace-trimmed listener-name comparison for uniqueness checks.
    private static bool SameName(string first, string second)
    {
        return string.Equals(first?.Trim(), second?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // Builds a solid brush from a #RRGGBB string (used by SetBrush/SetStatus).
    private static SolidColorBrush Brush(string hex)
    {
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    // Flattens an exception and all its inner exceptions into one "Type: message -> ..."
    // line, so the log shows the real root cause behind a start/stop failure.
    private static string FormatExceptionChain(Exception exception)
    {
        StringBuilder builder = new StringBuilder();
        Exception current = exception;
        while (current != null)
        {
            if (builder.Length > 0)
            {
                builder.Append(" -> ");
            }

            builder.Append(current.GetType().Name).Append(": ").Append(current.Message);
            current = current.InnerException;
        }

        return builder.ToString();
    }


    // DPAPI-encrypts a secret (e.g. the access-user list) for the current Windows user, so
    // the settings file is useless if copied to another account/machine.
    private static string ProtectSetting(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(value);
        byte[] protectedBytes = ProtectedData.Protect(plainBytes, SettingsEntropy(), DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    // Reverses ProtectSetting; a blob that cannot be decrypted (foreign account, corruption)
    // yields an empty string rather than throwing, so a copied settings file still loads.
    private static string UnprotectSetting(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        try
        {
            byte[] protectedBytes = Convert.FromBase64String(value);
            byte[] plainBytes = ProtectedData.Unprotect(protectedBytes, SettingsEntropy(), DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return string.Empty;
        }
    }

    // Fixed additional entropy for the DPAPI protection - a constant salt tying the
    // encryption to this specific tool.
    private static byte[] SettingsEntropy()
    {
        return Encoding.UTF8.GetBytes("PLCcom.Mqtt.SampleApplications.Broker.Settings.v1");
    }

    // Per-user settings folder under %LOCALAPPDATA%\PLCcom\MQTT\BrokerTool, with a POSIX
    // ~/.config fallback so the tool also behaves on non-Windows test hosts.
    private static string SettingsRootDirectory()
    {
        string baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            baseDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(baseDirectory, "PLCcom", "MQTT", "BrokerTool");
    }

    // Full path of the settings file (settings.json in the per-user settings folder).
    private static string SettingsFilePath()
    {
        return Path.Combine(SettingsRootDirectory(), "settings.json");
    }

    // Folder that backs the broker's PKI store (own/trusted/issuer/rejected certificates).
    private static string DefaultPkiDirectory()
    {
        return Path.Combine(SettingsRootDirectory(), "pki");
    }

    // Parses the "user=password" text area into a lookup, one entry per non-comment line.
    // Malformed lines, empty names/passwords and duplicates are rejected with a clear
    // message naming the line number, so a typo is caught at start rather than silently
    // locking everyone out. Passwords are kept as UTF-8 bytes for constant-time comparison.
    private static IReadOnlyDictionary<string, byte[]> ParseAccessUsers(string text)
    {
        Dictionary<string, byte[]> users = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text))
        {
            return users;
        }

        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            int separator = line.IndexOf('=');
            if (separator <= 0)
            {
                throw new InvalidOperationException("Access user line " + (index + 1).ToString(CultureInfo.InvariantCulture) + " must use user=password.");
            }

            string userName = line.Substring(0, separator).Trim();
            string password = line.Substring(separator + 1);
            if (userName.Length == 0 || password.Length == 0)
            {
                throw new InvalidOperationException("Access user line " + (index + 1).ToString(CultureInfo.InvariantCulture) + " must contain a user name and a password.");
            }

            if (users.ContainsKey(userName))
            {
                throw new InvalidOperationException("Access user '" + userName + "' is configured more than once.");
            }

            users.Add(userName, Encoding.UTF8.GetBytes(password));
        }

        return users;
    }
    // Tiny adapter that lets the window register a plain delegate as an SDK diagnostic
    // listener: the SDK calls OnDiagnosticEvent, we forward straight to AppendDiagnostic.
    private sealed class UiDiagnosticListener : IPlccomMqttDiagnosticListener
    {
        private readonly Action<PlccomMqttDiagnosticEvent> sink;

        internal UiDiagnosticListener(Action<PlccomMqttDiagnosticEvent> sink)
        {
            this.sink = sink;
        }

        public void OnDiagnosticEvent(PlccomMqttDiagnosticEvent diagnosticEvent)
        {
            sink(diagnosticEvent);
        }
    }

    // Example implementation of the broker's access-validator hook, driven entirely by the
    // simple settings on the form: optionally require a user name, validate it against the
    // configured user=password list, require a TLS client certificate, and block a topic
    // prefix. It logs every decision so operators can see exactly why a client was allowed
    // or denied - it is meant as a readable reference, not a production authorization system.
    private sealed class SampleAccessValidator : IPlccomMqttBrokerAccessValidator
    {
        private readonly bool requireUserName;
        private readonly bool validateUserPassword;
        private readonly bool requireClientCertificate;
        private readonly string blockedTopicPrefix;
        private readonly IReadOnlyDictionary<string, byte[]> accessUsers;
        private readonly Action<string> log;

        internal SampleAccessValidator(bool requireUserName, bool validateUserPassword, bool requireClientCertificate, string blockedTopicPrefix, IReadOnlyDictionary<string, byte[]> accessUsers, Action<string> log)
        {
            this.requireUserName = requireUserName;
            this.validateUserPassword = validateUserPassword;
            this.requireClientCertificate = requireClientCertificate;
            this.blockedTopicPrefix = string.IsNullOrWhiteSpace(blockedTopicPrefix) ? string.Empty : blockedTopicPrefix.Trim();
            this.accessUsers = accessUsers ?? new Dictionary<string, byte[]>(StringComparer.Ordinal);
            this.log = log;
        }

        // Runs on every CONNECT: logs the request, then denies in priority order - missing
        // required client certificate, missing required user name, then bad user/password -
        // and otherwise allows the connection (carrying the user name into the session).
        public PlccomMqttBrokerAccessDecision ValidateConnect(PlccomMqttBrokerConnectContext context)
        {
            log("ACCESS CONNECT clientId=" + context.ClientId
                + " user=" + (context.UserName ?? string.Empty)
                + " passwordPresent=" + context.PasswordPresent.ToString()
                + " cert=" + context.HasClientCertificate.ToString()
                + " validateConfiguredUsers=" + validateUserPassword.ToString()
                + " configuredUsers=" + accessUsers.Count.ToString(CultureInfo.InvariantCulture));
            if (requireClientCertificate && !context.HasClientCertificate)
            {
                log("ACCESS DENY CONNECT clientId=" + context.ClientId + " user=" + (context.UserName ?? string.Empty) + " reason=client certificate required");
                return PlccomMqttBrokerAccessDecision.Deny(PlccomMqttBrokerAccessDeniedReason.NotAuthorized, "A TLS client certificate is required by the broker tool validator.");
            }

            if (requireUserName && string.IsNullOrWhiteSpace(context.UserName))
            {
                log("ACCESS DENY CONNECT clientId=" + context.ClientId + " reason=user name required");
                return PlccomMqttBrokerAccessDecision.Deny(PlccomMqttBrokerAccessDeniedReason.BadUserNameOrPassword, "A user name is required by the broker tool validator.");
            }

            if (validateUserPassword && !IsConfiguredUser(context))
            {
                log("ACCESS DENY CONNECT clientId=" + context.ClientId + " user=" + (context.UserName ?? string.Empty) + " reason=bad user name or password");
                return PlccomMqttBrokerAccessDecision.Deny(PlccomMqttBrokerAccessDeniedReason.BadUserNameOrPassword, "The supplied user name or password is not configured in the broker tool validator.");
            }

            return PlccomMqttBrokerAccessDecision.Allow(context.UserName);
        }

        // Checks the supplied credentials against the configured list. The password compare
        // is constant-time (FixedTimeEquals) so a wrong password cannot be discovered byte
        // by byte via timing, and the supplied password buffer is wiped afterwards so it does
        // not linger in memory - small touches, but the right habits even in a sample.
        private bool IsConfiguredUser(PlccomMqttBrokerConnectContext context)
        {
            string userName = context.UserName;
            if (string.IsNullOrWhiteSpace(userName) || !accessUsers.TryGetValue(userName, out byte[] expectedPassword))
            {
                return false;
            }

            byte[] suppliedPassword = context.Password;
            try
            {
                return suppliedPassword != null
                    && expectedPassword != null
                    && suppliedPassword.Length == expectedPassword.Length
#if NETFRAMEWORK
                    && Net48Compat.FixedTimeEquals(suppliedPassword, expectedPassword);
#else
                    && CryptographicOperations.FixedTimeEquals(suppliedPassword, expectedPassword);
#endif
            }
            finally
            {
                if (suppliedPassword != null)
                {
                    Array.Clear(suppliedPassword, 0, suppliedPassword.Length);
                }
            }
        }

        // Denies a publish to a topic under the configured blocked prefix; otherwise allows.
        public PlccomMqttBrokerAccessDecision ValidatePublish(PlccomMqttBrokerPublishContext context)
        {
            if (IsBlocked(context.TopicName))
            {
                log("ACCESS DENY PUBLISH clientId=" + context.ClientId + " topic=" + context.TopicName);
                return PlccomMqttBrokerAccessDecision.Deny(PlccomMqttBrokerAccessDeniedReason.NotAuthorized, "Topic is blocked by the broker tool validator.");
            }

            return PlccomMqttBrokerAccessDecision.Allow();
        }

        // Denies a subscription to a filter under the configured blocked prefix; else allows.
        public PlccomMqttBrokerAccessDecision ValidateSubscribe(PlccomMqttBrokerSubscriptionContext context)
        {
            if (IsBlocked(context.TopicFilter))
            {
                log("ACCESS DENY SUBSCRIBE clientId=" + context.ClientId + " topic=" + context.TopicFilter);
                return PlccomMqttBrokerAccessDecision.Deny(PlccomMqttBrokerAccessDeniedReason.NotAuthorized, "Topic is blocked by the broker tool validator.");
            }

            return PlccomMqttBrokerAccessDecision.Allow();
        }

        // Unsubscribe is always allowed - there is no reason to trap a client in a filter.
        public PlccomMqttBrokerAccessDecision ValidateUnsubscribe(PlccomMqttBrokerSubscriptionContext context)
        {
            return PlccomMqttBrokerAccessDecision.Allow();
        }

        // True when a blocked prefix is configured and the topic starts with it.
        private bool IsBlocked(string topic)
        {
            return blockedTopicPrefix.Length > 0
                && topic != null
                && topic.StartsWith(blockedTopicPrefix, StringComparison.Ordinal);
        }
    }
}

// The four transports a listener can use. Tls and SecureWebSocket are the secure pair
// that carry a server certificate and a client-certificate mode.
internal enum ListenerTransport
{
    Tcp,
    Tls,
    WebSocket,
    SecureWebSocket
}

// One row in the listener grid and the in-memory model behind it. It implements
// INotifyPropertyChanged so edits reflect live in the grid, exposes a display-friendly
// Endpoint/CertificateDisplay, and can round-trip to and from ListenerSettings for saving.
internal sealed class ListenerRow : INotifyPropertyChanged
{
    private string defaultCertificateText;

    public event PropertyChangedEventHandler PropertyChanged;

    public ListenerTransport Transport { get; set; }

    public string Name { get; set; }

    public string BindAddress { get; set; }

    public int Port { get; set; }

    public string CertificateAlias { get; set; }

    public string CertificatePassword { get; set; } = string.Empty;

    public string ClientCertificateMode { get; set; } = "NONE";

    public string DefaultCertificateText
    {
        get => defaultCertificateText;
        set
        {
            defaultCertificateText = value;
            OnPropertyChanged(nameof(CertificateDisplay));
        }
    }

    public string Endpoint
    {
        get
        {
            string scheme;
            switch (Transport)
            {
                case ListenerTransport.Tls:
                    scheme = "mqtts";
                    break;
                case ListenerTransport.WebSocket:
                    scheme = "ws";
                    break;
                case ListenerTransport.SecureWebSocket:
                    scheme = "wss";
                    break;
                default:
                    scheme = "mqtt";
                    break;
            }

            string suffix = Transport == ListenerTransport.WebSocket || Transport == ListenerTransport.SecureWebSocket ? "/mqtt" : string.Empty;
            return scheme + "://" + BindAddress + ":" + Port.ToString(CultureInfo.InvariantCulture) + suffix;
        }
    }

    public string CertificateDisplay
    {
        get
        {
            if (!IsSecureTransport(Transport))
            {
                return string.Empty;
            }

            return string.IsNullOrWhiteSpace(CertificateAlias) ? defaultCertificateText : CertificateAlias;
        }
    }

    public string ClientCertificateModeDisplay => IsSecureTransport(Transport) ? NormalizeClientCertificateMode(ClientCertificateMode) : string.Empty;

    // Factory for a new row, normalising the certificate alias and forcing the client-cert
    // mode to NONE for non-secure transports so a TCP/WS row never carries TLS-only settings.
    public static ListenerRow Create(ListenerTransport transport, string name, string bindAddress, int port, string certificateAlias, string defaultCertificateText, string clientCertificateMode, string certificatePassword)
    {
        return new ListenerRow
        {
            Transport = transport,
            Name = name,
            BindAddress = bindAddress,
            Port = port,
            CertificateAlias = NormalizeAlias(certificateAlias),
            DefaultCertificateText = defaultCertificateText,
            ClientCertificateMode = IsSecureTransport(transport) ? NormalizeClientCertificateMode(clientCertificateMode) : "NONE"
        };
    }

    // A detached copy of this row - the editor edits the clone so cancelling changes nothing.
    public ListenerRow Clone(string defaultCertificateText)
    {
        return Create(Transport, Name, BindAddress, Port, CertificateAlias, defaultCertificateText, ClientCertificateMode, CertificatePassword);
    }

    // Serialised form for settings.json; the certificate password is DPAPI-protected via the
    // supplied delegate so it is never written in clear text.
    public ListenerSettings ToSettings(Func<string, string> protectSetting)
    {
        return new ListenerSettings
        {
            Transport = Transport.ToString(),
            Name = Name,
            BindAddress = BindAddress,
            Port = Port,
            CertificateAlias = CertificateAlias,
            CertificatePasswordProtected = protectSetting == null ? null : protectSetting(CertificatePassword),
            ClientCertificateMode = ClientCertificateMode
        };
    }

    // Rebuilds a row from its serialised form, returning null for a missing or unrecognised
    // transport so a corrupt entry is skipped rather than crashing the load.
    public static ListenerRow FromSettings(ListenerSettings settings, string defaultCertificateText, string defaultClientCertificateMode, string certificatePassword)
    {
        if (settings == null || !Enum.TryParse(settings.Transport, true, out ListenerTransport transport))
        {
            return null;
        }

        string bindAddress = string.IsNullOrWhiteSpace(settings.BindAddress) ? "127.0.0.1" : settings.BindAddress.Trim();
        int port = settings.Port < 0 || settings.Port > 65535 ? 1883 : settings.Port;
        string name = string.IsNullOrWhiteSpace(settings.Name) ? transport.ToString() : settings.Name.Trim();
        string clientCertificateMode = string.IsNullOrWhiteSpace(settings.ClientCertificateMode)
            ? defaultClientCertificateMode
            : settings.ClientCertificateMode;
        return Create(transport, name, bindAddress, port, settings.CertificateAlias, defaultCertificateText, clientCertificateMode, certificatePassword);
    }

    // Raises PropertyChanged for the derived display columns after an edit, so the grid
    // re-reads the endpoint and certificate text without rebuilding the whole row list.
    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Endpoint));
        OnPropertyChanged(nameof(CertificateDisplay));
        OnPropertyChanged(nameof(ClientCertificateModeDisplay));
    }

    // TLS and secure-WebSocket are the transports that carry a certificate + client-cert mode.
    internal static bool IsSecureTransport(ListenerTransport transport)
    {
        return transport == ListenerTransport.Tls || transport == ListenerTransport.SecureWebSocket;
    }

    // Canonicalises a client-certificate mode string to exactly REQUIRED/OPTIONAL/NONE.
    internal static string NormalizeClientCertificateMode(string value)
    {
        if (string.Equals(value, "REQUIRED", StringComparison.OrdinalIgnoreCase))
        {
            return "REQUIRED";
        }

        if (string.Equals(value, "OPTIONAL", StringComparison.OrdinalIgnoreCase))
        {
            return "OPTIONAL";
        }

        return "NONE";
    }

    // Trims an alias, mapping blank to null (the "use the default certificate" signal).
    private static string NormalizeAlias(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

// One immutable name/value pair in the admin/statistics grid.
internal sealed class StatisticRow
{
    internal StatisticRow(string name, string value)
    {
        Name = name;
        Value = value;
    }

    public string Name { get; }

    public string Value { get; }
}

// Plain data record persisted to settings.json. Property defaults are the fresh-start
// defaults; secret fields (CertificatePassword, AccessUsers) hold DPAPI-protected blobs.
// CertificatePasswordProtected is the legacy single-password field kept for load-time
// migration; new configurations store the password per listener instead.
internal sealed class BrokerToolSettings
{

    public bool German { get; set; }

    public bool Dark { get; set; }

    public string LicenseUser { get; set; }

    public string LicenseSerial { get; set; }

    public string CertificatePasswordProtected { get; set; }

    public int MaxConnections { get; set; } = 128;

    public int SocketReadTimeoutMillis { get; set; } = 500;

    public string DiagnosticLevel { get; set; } = PlccomMqttDiagnosticLevel.Info.ToString();

    public int MaxLogLines { get; set; } = 5000;

    public string ClientCertificateMode { get; set; } = "NONE";


    public bool RequireUserName { get; set; }

    public bool ValidateUserPassword { get; set; }

    public bool RequireUserCertificate { get; set; }

    public string AccessUsersProtected { get; set; }

    public string BlockedTopicPrefix { get; set; } = string.Empty;

    public List<ListenerSettings> Listeners { get; set; } = new List<ListenerSettings>();
}

// Serialised form of a single listener inside BrokerToolSettings.
internal sealed class ListenerSettings
{
    public string Transport { get; set; }

    public string Name { get; set; }

    public string BindAddress { get; set; }

    public int Port { get; set; }

    public string CertificateAlias { get; set; }

    public string CertificatePasswordProtected { get; set; }

    public string ClientCertificateMode { get; set; }
}

// Modal editor for a single listener (transport, name, bind address, port, and for secure
// transports the server certificate and client-certificate mode). It is built in code and
// themed from the owner; it validates its fields on OK and writes them back into the row
// only when accepted, so cancelling changes nothing.
internal sealed class ListenerEditorDialog : Window
{
    private readonly ComboBox transportBox = new ComboBox();
    private readonly TextBox nameBox = new TextBox();
    private readonly TextBox bindAddressBox = new TextBox();
    private readonly TextBox portBox = new TextBox();
    private readonly ComboBox certificateBox = new ComboBox();
    private readonly PasswordBox certificatePasswordBox = new PasswordBox();
    private readonly ComboBox clientCertificateModeBox = new ComboBox();
    private readonly ListenerRow row;
    private readonly string defaultCertificateText;
    private readonly bool german;
    private readonly Func<string, bool> uniqueNameValidator;

    // Seeds the editor from the row being edited and remembers the collaborators it needs:
    // the certificate aliases to offer, the localized "default" caption, and a callback that
    // reports whether a proposed name is unique. Results are written back into the row on OK.
    internal ListenerEditorDialog(
        Window owner,
        ListenerRow row,
        IEnumerable<string> aliases,
        string defaultCertificateText,
        bool german,
        Func<string, bool> uniqueNameValidator)
    {
        this.row = row;
        this.defaultCertificateText = defaultCertificateText;
        this.german = german;
        this.uniqueNameValidator = uniqueNameValidator;
        Owner = owner;
        CopyThemeResources(owner);
        // Same PLCcom icon as the XAML windows; set in code because this dialog is built without XAML.
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/PLCcom.ico"));
        Title = german ? "Listener bearbeiten" : "Edit listener";
        Width = 800;
        Height = 700;
        MinWidth = 720;
        MinHeight = 620;
        Background = BrushResource("WindowBrush");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        BuildUi(aliases);
    }

    // Lays out the editor in code: a labelled form (transport, name, bind address, port,
    // and the certificate/password/client-mode fields) plus an OK/Cancel button bar. The
    // certificate fields are enabled only for secure transports (see UpdateCertificateState).
    private void BuildUi(IEnumerable<string> aliases)
    {
        DockPanel root = new DockPanel { Background = BrushResource("WindowBrush") };
        Grid grid = new Grid { Margin = new Thickness(22, 22, 22, 8), Background = BrushResource("WindowBrush") };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        transportBox.Items.Add(ListenerTransport.Tcp);
        transportBox.Items.Add(ListenerTransport.Tls);
        transportBox.Items.Add(ListenerTransport.WebSocket);
        transportBox.Items.Add(ListenerTransport.SecureWebSocket);
        transportBox.SelectedItem = row.Transport;
        transportBox.SelectionChanged += (sender, args) => UpdateCertificateState();

        AddRow(
            grid,
            0,
            german ? "Transport / Protokoll" : "Transport / protocol",
            german ? "Netzwerkart dieses Listener-Ports." : "Network type used by this listener port.",
            transportBox);
        nameBox.Text = row.Name;
        AddRow(
            grid,
            1,
            german ? "Listener-Name" : "Listener name",
            german ? "Eindeutiger Anzeigename in der Listener-Tabelle." : "Unique display name shown in the listener table.",
            nameBox);
        bindAddressBox.Text = row.BindAddress;
        AddRow(
            grid,
            2,
            german ? "Bind-Adresse / Host" : "Bind address / host",
            german ? "Adresse, auf der der Broker lauscht, z.B. 127.0.0.1, 0.0.0.0 oder Hostname." : "Address the broker listens on, for example 127.0.0.1, 0.0.0.0 or a host name.",
            bindAddressBox);
        portBox.Text = row.Port.ToString(CultureInfo.InvariantCulture);
        AddRow(
            grid,
            3,
            german ? "TCP-Port" : "TCP port",
            german ? "Portnummer fuer diesen Listener, 0 bis 65535." : "Port number used by this listener, 0 through 65535.",
            portBox);

        certificateBox.Items.Add(new CertificateChoice(defaultCertificateText, null));
        foreach (string alias in aliases ?? Enumerable.Empty<string>())
        {
            if (!string.IsNullOrWhiteSpace(alias))
            {
                certificateBox.Items.Add(new CertificateChoice(alias.Trim(), alias.Trim()));
            }
        }

        SelectCertificate(row.CertificateAlias);
        AddRow(
            grid,
            4,
            german ? "Serverzertifikat" : "Server certificate",
            german ? "Nur TLS/WSS: Broker-Zertifikat fuer diesen Listener. Standard erzeugt/verwendet das Broker-Standardzertifikat." : "TLS/WSS only: broker certificate for this listener. Default creates/uses the broker default certificate.",
            certificateBox);
        certificatePasswordBox.Password = row.CertificatePassword ?? string.Empty;
        AddRow(
            grid,
            5,
            german ? "Passwort zum Serverzertifikat" : "Server certificate password",
            german ? "Nur TLS/WSS: Passwort fuer das oben gewaehlte Serverzertifikat. Es gehoert nur zu diesem Listener." : "TLS/WSS only: password for the selected server certificate. It belongs only to this listener.",
            certificatePasswordBox);

        clientCertificateModeBox.Items.Add("NONE");
        clientCertificateModeBox.Items.Add("OPTIONAL");
        clientCertificateModeBox.Items.Add("REQUIRED");
        SelectClientCertificateMode(row.ClientCertificateMode);
        AddRow(
            grid,
            6,
            german ? "Client-Zertifikatsmodus" : "Client certificate mode",
            german ? "Nur TLS/WSS: NONE fordert kein Client-Zertifikat an, OPTIONAL akzeptiert beides, REQUIRED verlangt mTLS im TLS-Handshake." : "TLS/WSS only: NONE does not request a client certificate, OPTIONAL accepts both, REQUIRED enforces mTLS during the TLS handshake.",
            clientCertificateModeBox);

        Border buttonBar = new Border
        {
            Background = BrushResource("SurfaceBrush"),
            BorderBrush = BrushResource("StrokeBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(22, 12, 22, 18)
        };
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button ok = new Button { Content = "OK", Width = 132, MinHeight = 36, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
        Button cancel = new Button { Content = german ? "Abbrechen" : "Cancel", Width = 132, MinHeight = 36, IsCancel = true };
        ok.Click += Ok_Click;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        buttonBar.Child = buttons;
        DockPanel.SetDock(buttonBar, Dock.Bottom);
        root.Children.Add(buttonBar);

        ScrollViewer scroller = new ScrollViewer
        {
            Content = grid,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false
        };
        root.Children.Add(scroller);

        Content = root;
        UpdateCertificateState();
    }

    // Adds one labelled field to the editor grid: a bold caption with a muted help line in
    // column 0 and the control in column 1, wiring the help text as the control's tooltip.
    private void AddRow(Grid grid, int rowIndex, string label, string description, Control control)
    {
        StackPanel labelPanel = new StackPanel { Margin = new Thickness(0, 0, 18, 16) };
        TextBlock title = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top };
        TextBlock hint = new TextBlock
        {
            Text = description,
            Foreground = BrushResource("MutedTextBrush"),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };
        labelPanel.Children.Add(title);
        labelPanel.Children.Add(hint);

        control.Margin = new Thickness(0, 0, 0, 16);
        control.MinHeight = 34;
        control.ToolTip = description;
        Grid.SetRow(labelPanel, rowIndex);
        Grid.SetColumn(labelPanel, 0);
        Grid.SetRow(control, rowIndex);
        Grid.SetColumn(control, 1);
        grid.Children.Add(labelPanel);
        grid.Children.Add(control);
    }

    // Inherits the owner window's theme brushes so this code-built dialog matches the app.
    private void CopyThemeResources(Window owner)
    {
        if (owner == null)
        {
            return;
        }

        foreach (object key in owner.Resources.Keys)
        {
            Resources[key] = owner.Resources[key];
        }
    }

    // Looks up a themed brush, falling back to transparent if the key is somehow missing.
    private Brush BrushResource(string key)
    {
        return TryFindResource(key) as Brush ?? Brushes.Transparent;
    }

    // Validates the fields (unique non-empty name, non-empty bind address, port in range)
    // and, only when all pass, writes them back into the row and accepts the dialog. Each
    // failure shows a localized message and leaves the dialog open so nothing is committed.
    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string name = nameBox.Text == null ? string.Empty : nameBox.Text.Trim();
        if (!uniqueNameValidator(name))
        {
            MessageBox.Show(this, german ? "Der Listenername muss eindeutig und nicht leer sein." : "The listener name must be unique and not empty.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(bindAddressBox.Text))
        {
            MessageBox.Show(this, german ? "Die Bind-Adresse darf nicht leer sein." : "Bind address must not be empty.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(portBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port < 0 || port > 65535)
        {
            MessageBox.Show(this, german ? "Port muss zwischen 0 und 65535 liegen." : "Port must be between 0 and 65535.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        row.Transport = (ListenerTransport)transportBox.SelectedItem;
        row.Name = name;
        row.BindAddress = bindAddressBox.Text.Trim();
        row.Port = port;
        bool secure = ListenerRow.IsSecureTransport(row.Transport);
        row.CertificateAlias = secure
            ? (certificateBox.SelectedItem as CertificateChoice)?.Alias
            : null;
        row.CertificatePassword = secure ? certificatePasswordBox.Password : string.Empty;
        row.ClientCertificateMode = secure
            ? ListenerRow.NormalizeClientCertificateMode(Convert.ToString(clientCertificateModeBox.SelectedItem, CultureInfo.InvariantCulture))
            : "NONE";
        row.Refresh();
        DialogResult = true;
    }

    // Enables the certificate/password/client-mode inputs only for secure transports, and
    // clears them for plain TCP/WebSocket so a non-secure listener never carries stray
    // certificate settings. Re-run whenever the transport selection changes.
    private void UpdateCertificateState()
    {
        ListenerTransport transport = transportBox.SelectedItem is ListenerTransport selected ? selected : ListenerTransport.Tcp;
        bool secure = ListenerRow.IsSecureTransport(transport);
        certificateBox.IsEnabled = secure;
        certificatePasswordBox.IsEnabled = secure;
        clientCertificateModeBox.IsEnabled = secure;
        if (!secure)
        {
            SelectCertificate(null);
            certificatePasswordBox.Password = string.Empty;
            SelectClientCertificateMode("NONE");
        }
    }

    // Selects the certificate entry for the given alias, or the first entry (the default
    // certificate) when the alias is not found in the list.
    private void SelectCertificate(string alias)
    {
        foreach (object item in certificateBox.Items)
        {
            if (item is CertificateChoice choice && string.Equals(choice.Alias, alias, StringComparison.OrdinalIgnoreCase))
            {
                certificateBox.SelectedItem = choice;
                return;
            }
        }

        certificateBox.SelectedIndex = 0;
    }

    // Selects the normalised client-certificate mode, defaulting to NONE for an unknown value.
    private void SelectClientCertificateMode(string value)
    {
        string normalized = ListenerRow.NormalizeClientCertificateMode(value);
        clientCertificateModeBox.SelectedItem = clientCertificateModeBox.Items.Contains(normalized) ? normalized : "NONE";
    }
    // An entry in the certificate drop-down: a friendly display Text with the underlying
    // store Alias behind it (null Alias = the built-in default certificate). ToString drives
    // what the combo box shows.
    private sealed class CertificateChoice
    {
        internal CertificateChoice(string text, string alias)
        {
            Text = text;
            Alias = alias;
        }

        internal string Text { get; }

        internal string Alias { get; }

        public override string ToString()
        {
            return Text;
        }
    }
}

