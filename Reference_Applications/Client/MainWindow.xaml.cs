using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Microsoft.Win32;
using PLCcom.Mqtt;
using PLCcom.Mqtt.Client;
using PLCcom.Mqtt.Diagnostics;
using PLCcom.Mqtt.Pki;

namespace PLCcom.Mqtt.SampleApplications.Client;

// The client tool's single window. It is a thin, friendly shell around the
// PLCcom.Mqtt.Client SDK: the tabs gather connection, publish, subscribe and
// request/response settings, the code-behind turns them into SDK calls, and every
// SDK callback is funnelled back onto the UI thread and written to the log. Nothing
// here is protocol logic - that all lives in the SDK; this file is only about
// presenting it comfortably and remembering the operator's choices between runs.
internal partial class MainWindow : Window
{
    // --- Live UI state ---------------------------------------------------------
    private readonly ObservableCollection<MessageRow> messages = new ObservableCollection<MessageRow>();
    // Subscriptions we opened, kept so we can dispose them cleanly on disconnect.
    private readonly List<IPlccomMqttSubscriptionHandle> subscriptions = new List<IPlccomMqttSubscriptionHandle>();
    private readonly PlccomMqttPkiStore clientPkiStore;

    // --- "Receive one message" helper for the request/response tab -------------
    // The gate guards the single-shot completion source so a late delivery cannot
    // race a fresh wait; pendingReceiveOnce is non-null only while someone waits.
    private readonly object receiveOnceGate = new object();
    private TaskCompletionSource<PlccomMqttMessage> pendingReceiveOnce;

    // --- Connection ------------------------------------------------------------
    private PlccomMqttClient client;          // null while disconnected
    private bool reconnecting;                // true between a drop and the next successful reconnect

    // --- Publish payload editor ------------------------------------------------
    private string currentPayloadFormat = PayloadFormats.Plaintext;
    // While true, changing the format combo must NOT re-encode the editor text. It
    // is set during construction (see the constructor) so the initial selection does
    // not scramble the sample payload before the user has touched anything.
    private bool suppressPublishFormatChange = true;

    // --- Log output cap --------------------------------------------------------
    // Log output is capped to avoid unbounded memory growth (especially with DEBUG payloads).
    private const int DefaultMaxLogLines = 5000;
    private const int LogTrimBatch = 200;
    private int maxLogLines = DefaultMaxLogLines;
    private int logLineCount;
    // Detached large log viewer; null while closed. It mirrors the docked log live
    // and holds no history of its own, so the max-lines cap keeps applying.
    private LogWindow logWindow;

    // --- Bookkeeping -----------------------------------------------------------
    // True while the constructor runs. SaveSettings is suppressed until it clears so control
    // events firing during construction cannot overwrite the stored settings with defaults.
    private bool initializing = true;
    private bool german;
    private bool dark = true;
    private string clientCertificateAlias;

    // --- Last Will defaults ----------------------------------------------------
    // Sensible starting values for the Last Will dialog; overwritten by stored
    // settings on load and by the dialog when the operator edits them.
    private string willTopic = "plccom/tool/client/status";
    private string willPayload = "Client disconnected unexpectedly";
    private int willQosIndex = 1;
    private bool willRetain;
    private long willDelaySeconds;
    private long willExpirySeconds;
    private string willContentType = "text/plain";

    public MainWindow()
    {
        // Order matters here: build controls, seed their option lists, then overlay
        // stored settings, and only afterwards apply language/theme so every control
        // exists before we try to translate or recolour it.
        clientPkiStore = new PlccomMqttPkiStore(ClientPkiDirectory());
        InitializeComponent();
        MessagesGrid.ItemsSource = messages;
        InitializeOptions();
        LoadSettings();
        ApplyLanguage();
        ApplyTheme();
        UpdateTitle();
        SetConnected(false);
        // Let the payload-format selector convert the editor only from now on; the
        // selection changes above are initialization, not a user-driven format switch.
        currentPayloadFormat = SelectedPayloadFormat();
        suppressPublishFormatChange = false;
        // From this point control events are real user intent, so settings may be saved.
        initializing = false;
        AppendLog("Client tool is ready. Enter license and endpoint details, then connect.");
    }

    // Cleanly tear down the live connection and persist the operator's settings when
    // the window closes, so the next launch comes back exactly as they left it.
    protected override void OnClosed(EventArgs e)
    {
        DisconnectClient();
        SaveSettings();
        base.OnClosed(e);
    }

    // Seeds every drop-down with its fixed choices and picks safe defaults. Runs before
    // LoadSettings so stored selections have valid items to land on.
    private void InitializeOptions()
    {
        ProtocolBox.Items.Add("AUTO");
        ProtocolBox.Items.Add("MQTT 3.1.1");
        ProtocolBox.Items.Add("MQTT 5.0");
        ProtocolBox.SelectedIndex = 0;
        PublishFormatBox.Items.Add(PayloadFormats.Plaintext);
        PublishFormatBox.Items.Add(PayloadFormats.Json);
        PublishFormatBox.Items.Add(PayloadFormats.Base64);
        PublishFormatBox.Items.Add(PayloadFormats.Hex);
        PublishFormatBox.SelectedIndex = 0;
        PublishQosBox.Items.Add("QoS 0");
        PublishQosBox.Items.Add("QoS 1");
        PublishQosBox.Items.Add("QoS 2");
        SubscribeQosBox.Items.Add("QoS 0");
        SubscribeQosBox.Items.Add("QoS 1");
        SubscribeQosBox.Items.Add("QoS 2");
        RetainHandlingBox.Items.Add("Send retained now");
        RetainHandlingBox.Items.Add("Only if new");
        RetainHandlingBox.Items.Add("Do not send retained");
        RetainHandlingBox.SelectedIndex = 0;
        SelectMaxLogLines(DefaultMaxLogLines);
        SelectDiagnosticLevel(PlccomMqttDiagnosticLevel.Info.ToString());
        ReloadClientCertificateAliases(null);
    }

    // Restores the operator's last session from disk. Every field is defensively
    // healed: out-of-range numbers, empty required strings and unknown selections
    // fall back to the built-in defaults rather than producing an unusable form.
    private void LoadSettings()
    {
        ClientToolSettings settings = ReadSettings();
        if (settings == null)
        {
            // First run (or a wiped file): keep the defaults already on the controls.
            return;
        }

        german = settings.German;
        dark = settings.Dark;
        LicenseUserBox.Text = settings.LicenseUser ?? string.Empty;
        LicenseSerialBox.Text = settings.LicenseSerial ?? string.Empty;
        // Heal empty/wiped values by keeping the built-in defaults: an empty endpoint or
        // client id cannot be used to connect, so a blank stored value falls back.
        EndpointBox.Text = string.IsNullOrWhiteSpace(settings.Endpoint) ? EndpointBox.Text : settings.Endpoint;
        ClientIdBox.Text = string.IsNullOrWhiteSpace(settings.ClientId) ? ClientIdBox.Text : settings.ClientId;
        ProtocolBox.SelectedIndex = SafeSelectedIndex(ProtocolBox, settings.ProtocolIndex, 0);
        CleanStartBox.IsChecked = settings.CleanStart;
        AutomaticReconnectBox.IsChecked = settings.AutomaticReconnect;
        SendClientCertificateBox.IsChecked = settings.SendClientCertificate;
        clientCertificateAlias = settings.ClientCertificateAlias ?? string.Empty;
        ReloadClientCertificateAliases(clientCertificateAlias);
        WillBox.IsChecked = settings.WillEnabled;
        willTopic = settings.WillTopic ?? willTopic;
        willPayload = settings.WillPayload ?? willPayload;
        willQosIndex = settings.WillQosIndex < 0 || settings.WillQosIndex > 2 ? willQosIndex : settings.WillQosIndex;
        willRetain = settings.WillRetain;
        willDelaySeconds = settings.WillDelaySeconds < 0 ? 0L : settings.WillDelaySeconds;
        willExpirySeconds = settings.WillExpirySeconds < 0 ? 0L : settings.WillExpirySeconds;
        willContentType = settings.WillContentType ?? willContentType;
        UserBox.Text = settings.UserName ?? string.Empty;
        PasswordBox.Password = UnprotectSetting(settings.PasswordProtected);
        ClientCertificatePasswordBox.Password = UnprotectSetting(settings.ClientCertificatePasswordProtected);
        KeepAliveBox.Text = settings.KeepAliveSeconds <= 0 ? "60" : settings.KeepAliveSeconds.ToString(CultureInfo.InvariantCulture);
        TopicAliasMaximumBox.Text = settings.TopicAliasMaximum < 0 ? "8" : settings.TopicAliasMaximum.ToString(CultureInfo.InvariantCulture);
        ConnectTimeoutBox.Text = settings.ConnectTimeoutMillis <= 0 ? "10000" : settings.ConnectTimeoutMillis.ToString(CultureInfo.InvariantCulture);
        OperationTimeoutBox.Text = settings.OperationTimeoutMillis <= 0 ? "10000" : settings.OperationTimeoutMillis.ToString(CultureInfo.InvariantCulture);
        SelectDiagnosticLevel(settings.DiagnosticLevel);
        SelectMaxLogLines(settings.MaxLogLines <= 0 ? DefaultMaxLogLines : settings.MaxLogLines);
        PublishTopicBox.Text = settings.PublishTopic ?? PublishTopicBox.Text;
        PublishPayloadBox.Text = settings.PublishPayload ?? PublishPayloadBox.Text;
        SelectPayloadFormat(settings.PublishFormat);
        PublishQosBox.SelectedIndex = SafeSelectedIndex(PublishQosBox, settings.PublishQosIndex, 0);
        RetainBox.IsChecked = settings.PublishRetain;
        PublishContentTypeBox.Text = settings.PublishContentType ?? PublishContentTypeBox.Text;
        PublishExpiryBox.Text = settings.PublishExpirySeconds < 0 ? "0" : settings.PublishExpirySeconds.ToString(CultureInfo.InvariantCulture);
        PublishResponseTopicBox.Text = settings.PublishResponseTopic ?? string.Empty;
        PublishCorrelationDataBox.Text = settings.PublishCorrelationData ?? string.Empty;
        PublishUserPropertyNameBox.Text = settings.PublishUserPropertyName ?? string.Empty;
        PublishUserPropertyValueBox.Text = settings.PublishUserPropertyValue ?? string.Empty;
        SubscribeTopicBox.Text = settings.SubscribeTopic ?? SubscribeTopicBox.Text;
        SubscribeQosBox.SelectedIndex = SafeSelectedIndex(SubscribeQosBox, settings.SubscribeQosIndex, 0);
        SharedSubscriptionBox.IsChecked = settings.SharedSubscription;
        SharedGroupBox.Text = settings.SharedGroup ?? SharedGroupBox.Text;
        ReceiveTimeoutBox.Text = settings.ReceiveTimeoutMillis < 0 ? "1000" : settings.ReceiveTimeoutMillis.ToString(CultureInfo.InvariantCulture);
        NoLocalBox.IsChecked = settings.NoLocal;
        RetainAsPublishedBox.IsChecked = settings.RetainAsPublished;
        RetainHandlingBox.SelectedIndex = SafeSelectedIndex(RetainHandlingBox, settings.RetainHandlingIndex, 0);
        SubscriptionIdentifierBox.IsChecked = settings.SubscriptionIdentifier;
        SubscriptionIdentifierValueBox.Text = settings.SubscriptionIdentifierValue <= 0 ? "1" : settings.SubscriptionIdentifierValue.ToString(CultureInfo.InvariantCulture);
        RequestTopicBox.Text = settings.RequestTopic ?? RequestTopicBox.Text;
        ResponseTopicBox.Text = settings.ResponseTopic ?? ResponseTopicBox.Text;
        RequestPayloadBox.Text = settings.RequestPayload ?? RequestPayloadBox.Text;
    }

    // Snapshots every control back into the settings record and writes it as pretty JSON.
    // Passwords are DPAPI-protected; a failed write is logged but never crashes the tool.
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
            ClientToolSettings settings = new ClientToolSettings
            {
                German = german,
                Dark = dark,
                LicenseUser = LicenseUserBox.Text,
                LicenseSerial = LicenseSerialBox.Text,
                Endpoint = EndpointBox.Text,
                ClientId = ClientIdBox.Text,
                ProtocolIndex = ProtocolBox.SelectedIndex,
                CleanStart = CleanStartBox.IsChecked == true,
                AutomaticReconnect = AutomaticReconnectBox.IsChecked == true,
                SendClientCertificate = SendClientCertificateBox.IsChecked == true,
                ClientCertificateAlias = SelectedClientCertificateAlias(),
                WillEnabled = WillBox.IsChecked == true,
                WillTopic = willTopic,
                WillPayload = willPayload,
                WillQosIndex = willQosIndex,
                WillRetain = willRetain,
                WillDelaySeconds = willDelaySeconds,
                WillExpirySeconds = willExpirySeconds,
                WillContentType = willContentType,
                UserName = UserBox.Text,
                PasswordProtected = ProtectSetting(PasswordBox.Password),
                ClientCertificatePasswordProtected = ProtectSetting(ClientCertificatePasswordBox.Password),
                KeepAliveSeconds = ParseLong(KeepAliveBox.Text, 60L),
                TopicAliasMaximum = ParseLong(TopicAliasMaximumBox.Text, 8L),
                ConnectTimeoutMillis = ParseLong(ConnectTimeoutBox.Text, 10000L),
                OperationTimeoutMillis = ParseLong(OperationTimeoutBox.Text, 10000L),
                DiagnosticLevel = SelectedDiagnosticLevel().ToString(),
                MaxLogLines = SelectedMaxLogLines(),
                PublishTopic = PublishTopicBox.Text,
                PublishPayload = PublishPayloadBox.Text,
                PublishFormat = SelectedPayloadFormat(),
                PublishQosIndex = PublishQosBox.SelectedIndex,
                PublishRetain = RetainBox.IsChecked == true,
                PublishContentType = PublishContentTypeBox.Text,
                PublishExpirySeconds = ParseLong(PublishExpiryBox.Text, 0L),
                PublishResponseTopic = PublishResponseTopicBox.Text,
                PublishCorrelationData = PublishCorrelationDataBox.Text,
                PublishUserPropertyName = PublishUserPropertyNameBox.Text,
                PublishUserPropertyValue = PublishUserPropertyValueBox.Text,
                SubscribeTopic = SubscribeTopicBox.Text,
                SubscribeQosIndex = SubscribeQosBox.SelectedIndex,
                SharedSubscription = SharedSubscriptionBox.IsChecked == true,
                SharedGroup = SharedGroupBox.Text,
                ReceiveTimeoutMillis = ParseLong(ReceiveTimeoutBox.Text, 1000L),
                NoLocal = NoLocalBox.IsChecked == true,
                RetainAsPublished = RetainAsPublishedBox.IsChecked == true,
                RetainHandlingIndex = RetainHandlingBox.SelectedIndex,
                SubscriptionIdentifier = SubscriptionIdentifierBox.IsChecked == true,
                SubscriptionIdentifierValue = ParseLong(SubscriptionIdentifierValueBox.Text, 1L),
                RequestTopic = RequestTopicBox.Text,
                ResponseTopic = ResponseTopicBox.Text,
                RequestPayload = RequestPayloadBox.Text
            };

            string path = SettingsFilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            AppendLog("SETTINGS save failed: " + ex.Message);
        }
    }
    // Reads the settings file, or returns null when it is missing or unreadable. A
    // corrupt file is treated exactly like a first run rather than blocking startup.
    private static ClientToolSettings ReadSettings()
    {
        try
        {
            string path = SettingsFilePath();
            return File.Exists(path)
                ? JsonSerializer.Deserialize<ClientToolSettings>(File.ReadAllText(path, Encoding.UTF8))
                : null;
        }
        catch
        {
            return null;
        }
    }

    // Selects the given level in the footer combo box, tolerating a missing or unknown
    // stored value by falling back to Info - so a hand-edited settings file can never leave
    // the selector blank.
    private void SelectDiagnosticLevel(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Enum.TryParse(value, out PlccomMqttDiagnosticLevel level) || !Enum.IsDefined(typeof(PlccomMqttDiagnosticLevel), level))
        {
            level = PlccomMqttDiagnosticLevel.Info;
        }

        DiagnosticLevelBox.SelectedValue = level.ToString();
    }

    // Reads the currently selected level. If the selection is somehow invalid it self-heals
    // back to Info (and re-selects it) so callers always get a usable value.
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

    // Clamps a stored combo index to the items that actually exist, so a settings file
    // from an older build (with a different item count) can never select out of range.
    private static int SafeSelectedIndex(ComboBox comboBox, int requestedIndex, int fallback)
    {
        if (comboBox == null || comboBox.Items.Count == 0)
        {
            return -1;
        }

        int selectedIndex = requestedIndex >= 0 && requestedIndex < comboBox.Items.Count ? requestedIndex : fallback;
        return selectedIndex >= 0 && selectedIndex < comboBox.Items.Count ? selectedIndex : 0;
    }
    // Translates the visible text of each level item while keeping its stable Tag value.
    // Called from ApplyLanguage so the level names follow the UI language, but the value we
    // read back (the Tag) never changes.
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

    // Builds a fresh client from the current form and connects it on a background thread
    // (the connect handshake blocks, and we must not freeze the UI). We connect a
    // "candidate" first and only promote it to the live 'client' field once it succeeds,
    // so a failed attempt leaves the previous state untouched and is disposed cleanly.
    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        PlccomMqttClient nextClient = null;
        try
        {
            if (client != null && client.IsConnected)
            {
                AppendLog("Already connected.");
                return;
            }

            SaveSettings();
            SetStatus(Text("Connecting", "Verbinde"));
            nextClient = BuildClient();
            ConnectAttempt attempt = await Task.Run(() => TryConnect(nextClient));
            if (!attempt.Success)
            {
                AppendLog("CONNECT failed: " + FormatExceptionChain(attempt.Error));
                SetStatus(Text("Connect failed", "Verbindung fehlgeschlagen"));
                DisposeCandidateClient(nextClient);
                nextClient = null;
                SetConnected(false);
                return;
            }

            PlccomMqttConnectResult result = attempt.Result;
            EnsureGood(result, "CONNECT");
            client = nextClient;
            nextClient = null;
            SetConnected(true);
            AppendLog("CONNECT " + result.Quality + " protocol=" + result.ProtocolVersion);
            SetStatus(Text("Connected", "Verbunden"));
        }
        catch (Exception ex)
        {
            AppendLog("CONNECT failed: " + FormatExceptionChain(ex));
            SetStatus(Text("Connect failed", "Verbindung fehlgeschlagen"));
            DisposeCandidateClient(nextClient);
            DisconnectClient();
        }
    }

    // Persists the form and disconnects off-thread so the UI stays responsive during the
    // graceful DISCONNECT handshake.
    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        await Task.Run(() => DisconnectClient());
        SetStatus(Text("Disconnected", "Getrennt"));
    }

    // Encodes the editor text according to the selected payload format, then sends it
    // off-thread. The payload bytes themselves are not logged here - the SDK emits them
    // as a DEBUG diagnostic - so a confidential payload stays out of the log unless the
    // operator deliberately raises the diagnostic level to DEBUG.
    private async void PublishButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            PlccomMqttClient activeClient = RequireConnectedClient();
            string topic = PublishTopicBox.Text.Trim();
            EnsureTopicName(topic, Text("Publish Topic", "Publish-Topic"));
            string payloadFormat = SelectedPayloadFormat();
            byte[] payload = EncodePublishPayloadOrThrow(payloadFormat, PublishPayloadBox.Text);
            // The payload content itself is emitted by the SDK as a DEBUG diagnostic
            // (CLIENT_PUBLISH_PAYLOAD), so the tool only logs the send metadata here.
            AppendDebug("PUBLISH send topic=" + topic
                + " format=" + payloadFormat
                + " qos=" + QosLabel(PublishQosBox.SelectedIndex)
                + " retain=" + (RetainBox.IsChecked == true)
                + " payloadBytes=" + payload.Length);
            PlccomMqttClientPublishBuilder publishBuilder = CreateConfiguredPublishBuilder(activeClient, topic, payload, payloadFormat);
            PlccomMqttPublishResult result = await Task.Run(() => publishBuilder.Send());
            EnsureGood(result, "PUBLISH");
            string publishVerb = result.QualityOfService == PlccomMqttQualityOfService.AtMostOnce ? "PUBLISH sent without acknowledgement" : "PUBLISH acknowledged";
            AppendLog(publishVerb + " topic=" + result.TopicName + " qos=" + result.QualityOfService + " retain=" + result.Retain);
            SetStatus(Text("Message published", "Nachricht gesendet"));
        }
        catch (Exception ex)
        {
            AppendLog("PUBLISH failed: " + ex.Message);
            SetStatus(Text("Publish failed", "Senden fehlgeschlagen"));
        }
    }

    // Fires when the operator picks a different payload format; the real work is in
    // OnPublishFormatChanged (kept separate so we can also call it without an event).
    private void PublishFormatBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        OnPublishFormatChanged();
    }

    // Re-encodes the visible payload into the newly chosen format so the editor always
    // shows exactly the bytes that will be sent. Skipped during construction (see
    // suppressPublishFormatChange) and when the format did not actually change.
    private void OnPublishFormatChanged()
    {
        if (suppressPublishFormatChange)
        {
            return;
        }

        string newFormat = SelectedPayloadFormat();
        if (newFormat == null || newFormat == currentPayloadFormat)
        {
            return;
        }

        // Convert the visible payload into the newly selected format, so the editor
        // always shows exactly what will be sent. The current text is decoded to raw
        // bytes using the previous format, then re-rendered in the new format.
        string text = PublishPayloadBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            PublishPayloadBox.Text = newFormat == PayloadFormats.Json ? PayloadFormats.JsonTemplate : string.Empty;
        }
        else
        {
            byte[] bytes = PayloadFormats.DecodePayloadBytesLenient(currentPayloadFormat, text);
            PublishPayloadBox.Text = PayloadFormats.EncodePayloadText(newFormat, bytes);
        }

        currentPayloadFormat = newFormat;
    }

    // Strict encode for the actual send: invalid Base64/Hex or malformed JSON is turned
    // into a friendly, localized PlccomMqttException instead of a raw framework error.
    private byte[] EncodePublishPayloadOrThrow(string payloadFormat, string text)
    {
        try
        {
            return PayloadFormats.EncodePublishPayload(payloadFormat, text);
        }
        catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is JsonException)
        {
            throw new PlccomMqttException(
                string.Format(CultureInfo.CurrentCulture, Text("The payload is not valid {0}.", "Der Payload ist kein korrektes {0}."), payloadFormat),
                ex);
        }
    }

    // The currently selected payload format, defaulting to Plaintext if nothing is chosen.
    private string SelectedPayloadFormat()
    {
        return PublishFormatBox.SelectedItem as string ?? PayloadFormats.Plaintext;
    }

    private void SelectPayloadFormat(string payloadFormat)
    {
        // Restore the saved format; an unknown or missing value falls back to Plaintext.
        for (int index = 0; index < PublishFormatBox.Items.Count; index++)
        {
            if ((PublishFormatBox.Items[index] as string) == payloadFormat)
            {
                PublishFormatBox.SelectedIndex = index;
                return;
            }
        }

        PublishFormatBox.SelectedIndex = 0;
    }

    // A retained message is cleared by publishing an empty, retained payload to the same
    // topic - that is the MQTT convention for "forget the retained value here".
    private async void DeleteRetainedButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            PlccomMqttClient activeClient = RequireConnectedClient();
            string topic = PublishTopicBox.Text.Trim();
            EnsureTopicName(topic, Text("Publish Topic", "Publish-Topic"));
            AppendDebug("DELETE RETAINED send topic=" + topic + " qos=AtLeastOnce retain=True payloadBytes=0");
            PlccomMqttClientPublishBuilder deleteBuilder = activeClient.CreatePublishBuilder(topic, Array.Empty<byte>())
                .WithQos1()
                .WithRetain(true);
            PlccomMqttPublishResult result = await Task.Run(() => deleteBuilder.Send());
            EnsureGood(result, "DELETE RETAINED");
            AppendLog("DELETE RETAINED " + topic);
            SetStatus(Text("Retained message deleted", "Retained-Nachricht geloescht"));
        }
        catch (Exception ex)
        {
            AppendLog("DELETE RETAINED failed: " + ex.Message);
            SetStatus(Text("Delete retained failed", "Retained loeschen fehlgeschlagen"));
        }
    }

    // Translates the publish tab into an SDK publish builder: retain flag, the UTF-8
    // payload-format indicator (text formats only), QoS and the optional MQTT 5 metadata.
    private PlccomMqttClientPublishBuilder CreateConfiguredPublishBuilder(PlccomMqttClient activeClient, string topic, byte[] payload, string payloadFormat)
    {
        PlccomMqttClientPublishBuilder builder = activeClient.CreatePublishBuilder(topic, payload)
            .WithRetain(RetainBox.IsChecked == true);
        if (PayloadFormats.IsTextPayloadFormat(payloadFormat))
        {
            // MQTT 5 Payload Format Indicator = UTF-8 only for the text formats.
            builder.WithPayloadFormatUtf8();
        }

        ApplyPublishQos(builder, PublishQosBox.SelectedIndex);
        ApplyPublishMetadata(builder);
        return builder;
    }

    // Adds the optional MQTT 5 publish properties, but only the ones the operator actually
    // filled in - empty fields are skipped so we never send blank content types or
    // zero-length user properties.
    private void ApplyPublishMetadata(PlccomMqttClientPublishBuilder builder)
    {
        string contentType = TrimOrNull(PublishContentTypeBox.Text);
        if (contentType != null)
        {
            builder.WithContentType(contentType);
        }

        long expirySeconds = ParseLong(PublishExpiryBox.Text, 0L);
        if (expirySeconds > 0)
        {
            builder.WithMessageExpirySeconds(expirySeconds);
        }

        string responseTopic = TrimOrNull(PublishResponseTopicBox.Text);
        if (responseTopic != null)
        {
            EnsureTopicName(responseTopic, Text("Response Topic", "Response-Topic"));
            builder.WithResponseTopic(responseTopic);
        }

        byte[] correlationData = Utf8OrNull(PublishCorrelationDataBox.Text);
        if (correlationData != null)
        {
            builder.WithCorrelationData(correlationData);
        }

        string userPropertyName = TrimOrNull(PublishUserPropertyNameBox.Text);
        string userPropertyValue = TrimOrNull(PublishUserPropertyValueBox.Text);
        if (userPropertyName != null && userPropertyValue != null)
        {
            builder.AddUserProperty(userPropertyName, userPropertyValue);
        }
    }
    // Subscribes to the topic filter with the chosen QoS and MQTT 5 options, sends off-thread,
    // and tracks the returned handle so it can be cleaned up on unsubscribe/disconnect.
    private async void SubscribeButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            PlccomMqttClient activeClient = RequireConnectedClient();
            string topicFilter = SubscribeTopicBox.Text.Trim();
            AppendDebug("SUBSCRIBE send topicFilter=" + topicFilter
                + " qos=" + QosLabel(SubscribeQosBox.SelectedIndex)
                + " shared=" + (SharedSubscriptionBox.IsChecked == true)
                + " noLocal=" + (NoLocalBox.IsChecked == true)
                + " retainAsPublished=" + (RetainAsPublishedBox.IsChecked == true));
            PlccomMqttClientSubscribeBuilder subscribeBuilder = activeClient.CreateSubscribeBuilder(topicFilter)
                .OnMessage(OnMessageReceived);
            ApplySubscribeQos(subscribeBuilder, SubscribeQosBox.SelectedIndex);
            ApplySubscribeOptions(subscribeBuilder);
            PlccomMqttSubscribeResult result = await Task.Run(() => subscribeBuilder.Send());
            EnsureGood(result, "SUBSCRIBE");
            lock (subscriptions)
            {
                subscriptions.Add(result);
            }

            AppendLog("SUBSCRIBE " + result.TopicFilter + " qos=" + result.GrantedQualityOfService);
            SetStatus(Text("Subscribed", "Abonniert"));
        }
        catch (Exception ex)
        {
            AppendLog("SUBSCRIBE failed: " + ex.Message);
            SetStatus(Text("Subscribe failed", "Abonnieren fehlgeschlagen"));
        }
    }


    // "Receive one message": waits for a single delivery on the subscribe topic, with a
    // timeout. It races three sources - a live push into pendingReceiveOnce, a message
    // already sitting in the session queue, and the timeout - and takes whichever wins.
    // A temporary subscription is opened only when the topic is not already subscribed,
    // and is torn down again in the finally block so we do not leak it.
    private async void ReceiveOnceButton_Click(object sender, RoutedEventArgs e)
    {
        TaskCompletionSource<PlccomMqttMessage> receiveOnce = null;
        Task<PlccomMqttMessage> queuedReceive = null;
        PlccomMqttSubscribeResult temporarySubscription = null;
        bool queuedMessageAlreadyLogged = false;
        try
        {
            SaveSettings();
            PlccomMqttClient activeClient = RequireConnectedClient();
            string topicFilter = SubscribeTopicBox.Text.Trim();
            long timeoutMillis = ParseLong(ReceiveTimeoutBox.Text, 1000L);
            long boundedTimeoutMillis = Math.Max(0L, Math.Min(timeoutMillis, int.MaxValue));
            bool hasExactSubscription = HasTrackedSubscription(topicFilter);
            receiveOnce = new TaskCompletionSource<PlccomMqttMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (receiveOnceGate)
            {
                // Only one single-shot wait may be armed at a time; the gate makes the
                // check-and-set atomic against the delivery callback on another thread.
                if (pendingReceiveOnce != null)
                {
                    throw new InvalidOperationException("Receive once is already waiting.");
                }

                pendingReceiveOnce = receiveOnce;
            }

            ReceiveOnceButton.IsEnabled = false;
            AppendDebug("RECEIVE once subscribe topicFilter=" + topicFilter
                + " qos=" + QosLabel(SubscribeQosBox.SelectedIndex)
                + " timeoutMillis=" + timeoutMillis.ToString(CultureInfo.InvariantCulture)
                + " existingSubscription=" + hasExactSubscription);

            if (!hasExactSubscription)
            {
                PlccomMqttClientSubscribeBuilder subscribeBuilder = activeClient.CreateSubscribeBuilder(topicFilter);
                ApplySubscribeQos(subscribeBuilder, SubscribeQosBox.SelectedIndex);
                ApplySubscribeOptions(subscribeBuilder);
                temporarySubscription = await Task.Run(() => subscribeBuilder.Send());
                EnsureGood(temporarySubscription, "RECEIVE SUBSCRIBE");
                AppendLog("RECEIVE SUBSCRIBE " + temporarySubscription.TopicFilter + " qos=" + temporarySubscription.GrantedQualityOfService);
                queuedReceive = Task.Run(() => ReceiveQueuedMessage(activeClient, boundedTimeoutMillis, receiveOnce));
            }

            Task waitTask = queuedReceive == null
                ? Task.Delay(TimeSpan.FromMilliseconds(boundedTimeoutMillis))
                : (Task)queuedReceive;
            await Task.WhenAny(receiveOnce.Task, waitTask);

            PlccomMqttMessage message = null;
            if (receiveOnce.Task.IsCompleted)
            {
                message = await receiveOnce.Task;
                queuedMessageAlreadyLogged = true;
            }
            else if (queuedReceive != null)
            {
                message = await queuedReceive;
            }

            if (message == null)
            {
                AppendLog("RECEIVE timeout after " + timeoutMillis.ToString(CultureInfo.InvariantCulture) + " ms.");
                SetStatus(Text("Receive timeout", "Empfang Timeout"));
                return;
            }

            if (!queuedMessageAlreadyLogged)
            {
                Dispatcher.Invoke(() => AddMessage(message));
            }

            AppendLog("RECEIVE " + message.TopicName + " qos=" + message.QualityOfService + " retain=" + message.Retain);
            SetStatus(Text("Message received", "Nachricht empfangen"));
        }
        catch (Exception ex)
        {
            AppendLog("RECEIVE failed: " + ex.Message);
            SetStatus(Text("Receive failed", "Empfang fehlgeschlagen"));
        }
        finally
        {
            if (receiveOnce != null)
            {
                lock (receiveOnceGate)
                {
                    if (ReferenceEquals(pendingReceiveOnce, receiveOnce))
                    {
                        pendingReceiveOnce = null;
                    }
                }
            }

            if (temporarySubscription != null && temporarySubscription.IsActive)
            {
                try
                {
                    PlccomMqttUnsubscribeResult unsubscribeResult = await Task.Run(() => temporarySubscription.Unsubscribe());
                    EnsureGood(unsubscribeResult, "RECEIVE UNSUBSCRIBE");
                    AppendDebug("RECEIVE UNSUBSCRIBE topicFilter=" + unsubscribeResult.TopicFilter);
                }
                catch (Exception ex)
                {
                    AppendLog("RECEIVE cleanup failed: " + ex.Message);
                }
            }

            ReceiveOnceButton.IsEnabled = client != null && client.IsConnected;
        }
    }

    // True if we already hold an active subscription for exactly this topic filter, so the
    // "receive once" path knows whether it must open a temporary subscription of its own.
    private bool HasTrackedSubscription(string topicFilter)
    {
        lock (subscriptions)
        {
            foreach (IPlccomMqttSubscriptionHandle handle in subscriptions)
            {
                if (handle.IsActive && string.Equals(handle.TopicFilter, topicFilter, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Drains a message from the SDK's session queue within the timeout. It polls in short
    // slices instead of one long blocking Receive so it can bail out early the moment the
    // live callback (callbackReceive) has already delivered a message - avoiding a double
    // wait when both paths are racing for the same single delivery.
    private static PlccomMqttMessage ReceiveQueuedMessage(
        PlccomMqttClient activeClient,
        long timeoutMillis,
        TaskCompletionSource<PlccomMqttMessage> callbackReceive)
    {
        if (timeoutMillis == 0L)
        {
            return activeClient.Receive(0L);
        }

        DateTime deadlineUtc = DateTime.UtcNow.AddMilliseconds(timeoutMillis);
        while (!callbackReceive.Task.IsCompleted)
        {
            long remainingMillis = (long)Math.Ceiling((deadlineUtc - DateTime.UtcNow).TotalMilliseconds);
            if (remainingMillis <= 0L)
            {
                return null;
            }

            int pollMillis = (int)Math.Min(remainingMillis, 100L);
            PlccomMqttMessage message = activeClient.Receive(pollMillis);
            if (message != null)
            {
                return message;
            }
        }

        return null;
    }
    // Unsubscribes every tracked subscription. The list is copied and cleared under the
    // lock first, then the actual unsubscribes run off-thread, so we never hold the lock
    // across blocking network calls.
    private async void UnsubscribeAllButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            PlccomMqttClient activeClient = RequireConnectedClient();
            _ = activeClient;
            bool debug = IsDebugLogging();
            int count = await Task.Run(() =>
            {
                List<IPlccomMqttSubscriptionHandle> copy;
                lock (subscriptions)
                {
                    copy = new List<IPlccomMqttSubscriptionHandle>(subscriptions);
                    subscriptions.Clear();
                }

                int unsubscribed = 0;
                foreach (IPlccomMqttSubscriptionHandle handle in copy)
                {
                    if (!handle.IsActive)
                    {
                        continue;
                    }

                    PlccomMqttUnsubscribeResult result = handle.Unsubscribe();
                    EnsureGood(result, "UNSUBSCRIBE");
                    AppendDebug(debug, "UNSUBSCRIBE send topicFilter=" + result.TopicFilter);
                    AppendLog("UNSUBSCRIBE " + result.TopicFilter);
                    unsubscribed++;
                }

                return unsubscribed;
            });
            SetStatus(Text("Subscriptions removed", "Subscriptions entfernt"));
            AppendLog("UNSUBSCRIBE ALL count=" + count);
        }
        catch (Exception ex)
        {
            AppendLog("UNSUBSCRIBE ALL failed: " + ex.Message);
            SetStatus(Text("Unsubscribe failed", "Abmelden fehlgeschlagen"));
        }
    }

    // Reads the subscribe-tab option controls and forwards them to the static overload.
    // Split this way so the option-mapping logic can be unit-tested without the UI.
    private void ApplySubscribeOptions(PlccomMqttClientSubscribeBuilder builder)
    {
        ApplySubscribeOptions(
            builder,
            SharedSubscriptionBox.IsChecked == true,
            SharedGroupBox.Text.Trim(),
            NoLocalBox.IsChecked == true,
            RetainAsPublishedBox.IsChecked == true,
            RetainHandlingBox.SelectedIndex,
            SubscriptionIdentifierBox.IsChecked == true,
            ParseInt(SubscriptionIdentifierValueBox.Text, 1));
    }

    // Applies the MQTT 5 subscribe options to the builder: shared-subscription group,
    // no-local, retain-as-published, the three retain-handling modes, and an optional
    // subscription identifier. Only the shared group and identifier are conditional; the
    // rest always map straight through.
    private static void ApplySubscribeOptions(
        PlccomMqttClientSubscribeBuilder builder,
        bool sharedSubscription,
        string sharedGroup,
        bool noLocal,
        bool retainAsPublished,
        int retainHandlingIndex,
        bool subscriptionIdentifierEnabled,
        int subscriptionIdentifierValue)
    {
        if (sharedSubscription)
        {
            builder.WithSharedSubscription(sharedGroup);
        }

        builder.WithNoLocal(noLocal)
            .WithRetainAsPublished(retainAsPublished);

        switch (retainHandlingIndex)
        {
            case 1:
                builder.WithRetainHandlingSendAtSubscribeIfNew();
                break;
            case 2:
                builder.WithRetainHandlingDoNotSend();
                break;
            default:
                builder.WithRetainHandlingSendAtSubscribe();
                break;
        }

        if (subscriptionIdentifierEnabled)
        {
            builder.WithSubscriptionIdentifier(subscriptionIdentifierValue);
        }
    }
    // MQTT 5 request/response round-trip: publish to the request topic with a response
    // topic and random correlation data, then wait (up to the timeout) for the matching
    // reply to arrive on the response topic. The SDK handles the correlation matching.
    private async void RequestButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            PlccomMqttClient activeClient = RequireConnectedClient();
            string requestTopic = RequestTopicBox.Text.Trim();
            string responseTopic = ResponseTopicBox.Text.Trim();
            EnsureTopicName(requestTopic, Text("Request Topic", "Request-Topic"));
            EnsureTopicName(responseTopic, Text("Response Topic", "Response-Topic"));
            string payload = RequestPayloadBox.Text;
            AppendDebug("REQUEST send topic=" + requestTopic
                + " responseTopic=" + responseTopic
                + " qos=AtLeastOnce timeoutMillis=5000 payloadChars=" + (payload == null ? 0 : payload.Length));
            PlccomMqttRequestResponseResult result = await Task.Run(() => activeClient.CreateRequestBuilder(requestTopic, payload)
                .WithResponseTopic(responseTopic)
                .WithResponseQos1()
                .WithRandomCorrelationData()
                .WithTimeoutMillis(5000)
                .Send());
            EnsureGood(result, "REQUEST");
            string responsePayload = result.Response == null ? string.Empty : result.Response.GetPayloadText();
            AppendLog("REQUEST " + requestTopic + " -> " + responsePayload);
            if (result.Response != null)
            {
                AddMessage(result.Response);
            }

            SetStatus(Text("Response received", "Antwort empfangen"));
        }
        catch (Exception ex)
        {
            AppendLog("REQUEST failed: " + ex.Message);
            SetStatus(Text("Request failed", "Request fehlgeschlagen"));
        }
    }

    // Opens the endpoint assistant (a small builder for the broker URL) and, if accepted,
    // copies the assembled endpoint back into the box and persists it.
    private void EndpointAssistantButton_Click(object sender, RoutedEventArgs e)
    {
        EndpointAssistantDialog dialog = new EndpointAssistantDialog(this, EndpointBox.Text);
        if (dialog.ShowDialog() == true)
        {
            EndpointBox.Text = dialog.Endpoint;
            SaveSettings();
        }
    }

    // Opens the certificate manager on the client's PKI store, then refreshes the own-cert
    // drop-down in case the operator added or removed an identity while it was open.
    private void CertificatesButton_Click(object sender, RoutedEventArgs e)
    {
        clientPkiStore.EnsureDirectories();
        CertificateManagerWindow dialog = new CertificateManagerWindow(clientPkiStore, german, dark);
        dialog.Owner = this;
        dialog.ShowDialog();
        ReloadClientCertificateAliases(SelectedClientCertificateAlias());
    }

    // Re-scan the PKI folder each time the drop-down opens, so a certificate added outside
    // the tool (or via the manager) shows up without restarting.
    private void ClientCertificateAliasBox_DropDownOpened(object sender, EventArgs e)
    {
        ReloadClientCertificateAliases(SelectedClientCertificateAlias());
    }

    // Remember the chosen own-certificate alias as soon as the operator picks one.
    private void ClientCertificateAliasBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        clientCertificateAlias = SelectedClientCertificateAlias();
        SaveSettings();
    }

    // Opens the Last Will editor and copies its result into our will fields on accept. The
    // values are applied to the actual client the next time it connects (see BuildClient).
    private void WillSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        WillSettingsDialog dialog = new WillSettingsDialog(this, german, willTopic, willPayload, willQosIndex, willRetain, willDelaySeconds, willExpirySeconds, willContentType);
        if (dialog.ShowDialog() == true)
        {
            willTopic = dialog.Topic;
            willPayload = dialog.Payload;
            willQosIndex = dialog.QosIndex;
            willRetain = dialog.Retain;
            willDelaySeconds = dialog.DelaySeconds;
            willExpirySeconds = dialog.ExpirySeconds;
            willContentType = dialog.ContentType;
            SaveSettings();
        }
    }

    // Toggles the UI language and re-applies it everywhere, then remembers the choice.
    private void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        german = !german;
        ApplyLanguage();
        SaveSettings();
    }

    // Toggles the light/dark theme and re-applies the palette, then remembers the choice.
    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        dark = !dark;
        ApplyTheme();
        SaveSettings();
    }

    // Opens the bundled offline help in the default browser, picking the language folder
    // that matches the current UI language. Missing help is reported in the log, not fatal.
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

    // Closes the window (which triggers OnClosed: disconnect + save settings).
    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    // Copies the whole log to the clipboard (a single space when empty, so SetText never
    // throws on an empty string).
    private void CopyLogButton_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(string.IsNullOrEmpty(LogBox.Text) ? " " : LogBox.Text);
    }

    // Saves the current log to a UTF-8 text file the operator chooses.
    private void SaveLogButton_Click(object sender, RoutedEventArgs e)
    {
        SaveFileDialog dialog = new SaveFileDialog
        {
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = "plccom-mqtt-client-log.txt"
        };
        if (dialog.ShowDialog(this) == true)
        {
            File.WriteAllText(dialog.FileName, LogBox.Text, Encoding.UTF8);
        }
    }

    // Clears the log (docked + detached viewer), its line counter and the message grid.
    private void ClearLogButton_Click(object sender, RoutedEventArgs e)
    {
        LogBox.Clear();
        logLineCount = 0;
        messages.Clear();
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

    // Clears only the received-messages grid, leaving the log untouched.
    private void ClearMessagesButton_Click(object sender, RoutedEventArgs e)
    {
        messages.Clear();
    }

    // Normal connect: use the form's client id and wire up the lifecycle callbacks.
    private PlccomMqttClient BuildClient()
    {
        return BuildClient(null, true);
    }

    // Translates the entire form into a configured (but not yet connected) SDK client.
    // clientIdOverride lets callers build a throwaway client with a different id; when
    // attachLifecycleHandlers is false we also skip auto-reconnect and the connected/
    // disconnected callbacks, which is what a one-shot helper client wants.
    private PlccomMqttClient BuildClient(string clientIdOverride, bool attachLifecycleHandlers)
    {
        string endpoint = BuildEndpoint();
        long operationTimeout = ParseLong(OperationTimeoutBox.Text, 10000L);
        string clientId = string.IsNullOrWhiteSpace(clientIdOverride) ? ClientIdBox.Text.Trim() : clientIdOverride.Trim();
        PlccomMqttClientBuilder builder = new PlccomMqttClientBuilder()
            // License from the license bar; the SDK enforces it in Build() and rejects an
            // invalid or expired key with a PlccomMqttLicenseException. Two empty fields are
            // not an absence but a deliberate request for evaluation mode, which runs for
            // 15 minutes during a debug session.
            .WithLicense(LicenseUserBox.Text ?? string.Empty, LicenseSerialBox.Text ?? string.Empty)
            .WithEndpoint(endpoint)
            .WithIdentifier(clientId)
            .WithCleanStart(CleanStartBox.IsChecked == true)
            .WithAutomaticReconnect(attachLifecycleHandlers && AutomaticReconnectBox.IsChecked == true)
            .WithKeepAliveSeconds(ParseInt(KeepAliveBox.Text, 60))
            .WithTopicAliasMaximum(ParseInt(TopicAliasMaximumBox.Text, 0))
            .WithConnectTimeoutMillis(ParseLong(ConnectTimeoutBox.Text, 10000L))
            .WithOperationTimeoutMillis(operationTimeout)
            .WithSocketReadTimeoutMillis((int)Math.Min(60000L, Math.Max(100L, operationTimeout)))
            .WithDiagnosticLevel(SelectedDiagnosticLevel())
            .WithDiagnosticListener(new UiDiagnosticListener(AppendDiagnostic));

        if (attachLifecycleHandlers)
        {
            builder.OnConnected(HandleClientConnected)
                .OnDisconnected(HandleClientDisconnected)
                .OnReconnectFailed(HandleReconnectFailed);
        }

        if (ProtocolBox.SelectedIndex == 1)
        {
            builder.UseMqtt311();
        }
        else if (ProtocolBox.SelectedIndex == 2)
        {
            builder.UseMqtt5();
        }
        else
        {
            builder.UseAutoProtocol();
        }

        if (!string.IsNullOrWhiteSpace(UserBox.Text) || PasswordBox.Password.Length > 0)
        {
            builder.WithUsernamePassword(UserBox.Text, Encoding.UTF8.GetBytes(PasswordBox.Password));
        }

        if (WillBox.IsChecked == true)
        {
            PlccomMqttClientWillBuilder willBuilder = builder.CreateWillBuilder(willTopic, willPayload)
                .WithRetain(willRetain)
                .WithPayloadFormatUtf8();
            ApplyWillQos(willBuilder, willQosIndex);
            if (willDelaySeconds > 0)
            {
                willBuilder.WithWillDelaySeconds(willDelaySeconds);
            }

            if (willExpirySeconds > 0)
            {
                willBuilder.WithMessageExpirySeconds(willExpirySeconds);
            }

            string willContentTypeValue = TrimOrNull(willContentType);
            if (willContentTypeValue != null)
            {
                willBuilder.WithContentType(willContentTypeValue);
            }

            willBuilder.Done();
        }

        // TLS turns on automatically for a secure scheme (mqtts/wss), or whenever the
        // operator wants to present an own client certificate even over a plain scheme.
        bool secureEndpoint = endpoint.StartsWith("mqtts://", StringComparison.OrdinalIgnoreCase) || endpoint.StartsWith("wss://", StringComparison.OrdinalIgnoreCase);
        if (secureEndpoint || SendClientCertificateBox.IsChecked == true)
        {
            PlccomMqttTlsOptions.Builder tlsBuilder = PlccomMqttTlsOptions.CreateBuilder()
                .WithHandshakeTimeoutMillis(ParseLong(ConnectTimeoutBox.Text, 10000L));
            // Trust decisions follow the PLCcom PKI folder rule: a broker certificate placed in
            // the trusted store (or issued by a CA from the issuer store) is accepted as-is - no
            // additional host-name binding is enforced on top of that decision.
            PlccomMqttPkiOptions pkiOptions = PlccomMqttPkiOptions.CreateBuilder()
                .PkiStore(clientPkiStore)
                .Build();
            tlsBuilder.WithPkiOptions(pkiOptions);
            if (SendClientCertificateBox.IsChecked == true)
            {
                string alias = SelectedClientCertificateAlias();
                if (string.IsNullOrWhiteSpace(alias))
                {
                    throw new InvalidOperationException("Select an own TLS client certificate alias before connecting.");
                }

                X509Certificate2 clientCertificate = clientPkiStore.LoadOwnIdentityCertificate(alias, ClientCertificatePasswordBox.Password);
                tlsBuilder.WithClientCertificate(clientCertificate);
            }

            builder.UseTls(tlsBuilder.Build());
        }

        return builder.Build();
    }

    // The endpoint to connect to: the trimmed box value, or a localhost TCP default when
    // the box is empty, so a blank field still yields a usable connection target.
    private string BuildEndpoint()
    {
        return string.IsNullOrWhiteSpace(EndpointBox.Text)
            ? "mqtt://127.0.0.1:1883"
            : EndpointBox.Text.Trim();
    }

    // Returns the live client or throws a clear error - a guard the publish/subscribe/
    // request handlers use so their catch blocks can report "not connected" uniformly.
    private PlccomMqttClient RequireConnectedClient()
    {
        if (client == null || !client.IsConnected)
        {
            throw new InvalidOperationException("The client is not connected.");
        }

        return client;
    }

    // Runs the blocking Connect on a worker thread and captures the outcome as a value
    // (success + result, or the exception) so the UI-thread caller can react without a
    // try/catch spanning the await.
    private static ConnectAttempt TryConnect(PlccomMqttClient candidate)
    {
        try
        {
            return new ConnectAttempt(candidate.Connect(), null);
        }
        catch (Exception ex)
        {
            return new ConnectAttempt(null, ex);
        }
    }

    // Disposes a client that failed to connect and was never promoted to the live field.
    // Any dispose error is swallowed - we are already on the failure path and just want to
    // release the socket.
    private static void DisposeCandidateClient(PlccomMqttClient candidate)
    {
        try
        {
            candidate?.Dispose();
        }
        catch
        {
        }
    }

    // Tears down the live client (graceful disconnect if still connected, then dispose)
    // and always resets the UI to the disconnected state in the finally block, so the
    // buttons never get stuck even if disconnect throws.
    private void DisconnectClient()
    {
        try
        {
            if (client != null)
            {
                if (client.IsConnected)
                {
                    client.Disconnect();
                }

                client.Dispose();
                client = null;
            }
        }
        catch (Exception ex)
        {
            AppendLog("DISCONNECT failed: " + ex.Message);
        }
        finally
        {
            Dispatcher.InvokeAsync(() =>
            {
                reconnecting = false;
                SetConnected(false);
            });
        }
    }

    // The three Handle* methods below are SDK lifecycle callbacks. They arrive on an SDK
    // worker thread (especially during auto-reconnect), so each one logs immediately and
    // then marshals any control updates onto the UI thread via Dispatcher.InvokeAsync.
    private void HandleClientConnected(PlccomMqttConnectedContext context)
    {
        AppendLog("CONNECTED clientId=" + context.ClientId + " protocol=" + context.NegotiatedProtocolVersion + " sessionPresent=" + context.SessionPresent);
        Dispatcher.InvokeAsync(() =>
        {
            reconnecting = false;
            SetConnected(true);
            SetStatus(Text("Connected", "Verbunden"));
        });
    }

    private void HandleClientDisconnected(PlccomMqttDisconnectedContext context)
    {
        AppendLog("DISCONNECTED clientId=" + context.ClientId + " graceful=" + context.Graceful + " cause=" + (context.Cause == null ? "" : context.Cause.Message));
        Dispatcher.InvokeAsync(() =>
        {
            bool automaticReconnect = client != null && client.Options.AutomaticReconnect && !context.Graceful;
            reconnecting = automaticReconnect;
            SetConnected(false);
            SetStatus(automaticReconnect ? Text("Reconnecting", "Verbinde erneut") : Text("Disconnected", "Getrennt"));
        });
    }

    private void HandleReconnectFailed(PlccomMqttReconnectFailedContext context)
    {
        AppendLog("RECONNECT FAILED clientId=" + context.ClientId + " cause=" + context.Cause.Message);
        Dispatcher.InvokeAsync(() =>
        {
            reconnecting = client != null && client.Options.AutomaticReconnect;
            SetConnected(false);
            SetStatus(Text("Reconnect failed", "Reconnect fehlgeschlagen"));
        });
    }

    // Subscription delivery callback (SDK thread). It shows the message in the grid and,
    // if a "receive once" wait is armed, hands the message off to it and disarms it under
    // the gate so the same delivery cannot be consumed twice.
    private void OnMessageReceived(PlccomMqttMessage message)
    {
        Dispatcher.Invoke(() => AddMessage(message));
        TaskCompletionSource<PlccomMqttMessage> receiveOnce = null;
        lock (receiveOnceGate)
        {
            receiveOnce = pendingReceiveOnce;
            pendingReceiveOnce = null;
        }

        receiveOnce?.TrySetResult(message);
    }

    // Inserts a received message at the top of the grid (newest first), caps the grid at
    // 500 rows, and logs the receive metadata. The payload bytes themselves are not logged
    // here - the SDK emits them as a DEBUG diagnostic instead.
    private void AddMessage(PlccomMqttMessage message)
    {
        messages.Insert(0, new MessageRow(DateTime.Now.ToString("HH:mm:ss.fff"), message.TopicName, message.QualityOfService.ToString(), message.Retain, message.GetPayloadText(), message.ContentType ?? string.Empty, FormatSubscriptionIdentifiers(message)));
        while (messages.Count > 500)
        {
            messages.RemoveAt(messages.Count - 1);
        }

        // The payload content itself is emitted by the SDK as a DEBUG diagnostic
        // (CLIENT_MESSAGE_PAYLOAD), so the tool only logs the receive metadata here.
        AppendLog("MESSAGE " + message.TopicName + " qos=" + message.QualityOfService + " retain=" + message.Retain);
        AppendDebug("MESSAGE details topic=" + message.TopicName
            + " qos=" + message.QualityOfService
            + " retain=" + message.Retain
            + " payloadBytes=" + message.Payload.Length
            + " contentType=" + (message.ContentType ?? string.Empty)
            + " subscriptionIds=" + FormatSubscriptionIdentifiers(message));
    }

    // Tool-side DEBUG lines are only written when the operator has the log at DEBUG level,
    // mirroring the SDK's own gating so the docked log stays quiet at INFO and above.
    private bool IsDebugLogging()
    {
        return SelectedDiagnosticLevel() == PlccomMqttDiagnosticLevel.Debug;
    }

    // Writes a DEBUG line, but only if the log level is currently DEBUG.
    private void AppendDebug(string line)
    {
        AppendDebug(IsDebugLogging(), line);
    }

    // Overload taking a precomputed flag, for hot paths that check the level once and
    // reuse it across a loop rather than re-reading the combo box for every line.
    private void AppendDebug(bool enabled, string line)
    {
        if (enabled)
        {
            AppendLog(PlccomMqttDiagnosticSeverity.Debug, "DEBUG " + line);
        }
    }

    // Receives every SDK diagnostic event (via UiDiagnosticListener) and renders it as one
    // readable log line with its structured context flattened out for quick scanning.
    private void AppendDiagnostic(PlccomMqttDiagnosticEvent diagnosticEvent)
    {
        AppendLog(diagnosticEvent.Severity, "DIAG " + diagnosticEvent.Severity + " " + diagnosticEvent.Code + " " + diagnosticEvent.Message + FormatDiagnosticContext(diagnosticEvent));
        HandleLicenseDiagnostic(diagnosticEvent);
    }

    // When the SDK ends operation itself (the evaluation window or an expiring license runs
    // out), that arrives as diagnostic events, not through the lifecycle callbacks - during a
    // reconnect cycle there is no live connection left to report a disconnect for, so without
    // this the header would show "Reconnecting" forever. The two codes fire only on that path;
    // a user-initiated Disconnect never emits them, so the normal flow cannot double up here.
    // Diagnostics arrive on SDK worker threads, hence the same marshalling as the handlers above.
    private void HandleLicenseDiagnostic(PlccomMqttDiagnosticEvent diagnosticEvent)
    {
        if (diagnosticEvent.Code != "CLIENT_LICENSE_STOPPED" && diagnosticEvent.Code != "CLIENT_RECONNECT_ABORTED")
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            reconnecting = false;
            SetConnected(false);
            SetStatus(Text("Disconnected", "Getrennt"));
        });
    }

    // Flattens the diagnostic event's optional context fields into a compact
    // "[key=value, ...]" suffix, skipping anything that is empty so the log stays tidy.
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


    // Convenience overload: guess a severity from the wording of the line (see
    // InferLogSeverity) so plain string logs still respect the level filter.
    private void AppendLog(string line)
    {
        AppendLog(InferLogSeverity(line), line);
    }

    // The single funnel for everything that reaches the log. It applies the level filter,
    // timestamps the line, appends it to both the docked log and the detached viewer, and
    // always marshals to the UI thread because callers may be on SDK worker threads.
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

    // Drops the oldest lines until the log is back within maxLogLines. It finds the cut
    // point by counting newlines, then removes that prefix in a single substring, and hands
    // the same cut to the detached viewer so both stay identical.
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
        // Selection changes during window construction must not touch settings or client.
        if (initializing)
        {
            return;
        }

        // Push the new level to a running client immediately; without a connection the
        // value is simply picked up by the next connect through BuildClient.
        client?.SetDiagnosticLevel(SelectedDiagnosticLevel());
        SaveSettings();
    }

    // Reads the "Max. lines" combo (its item Tag), defaulting when the value is missing or
    // not a positive number.
    private int SelectedMaxLogLines()
    {
        string value = Convert.ToString((MaxLinesBox.SelectedItem as ComboBoxItem)?.Tag, CultureInfo.InvariantCulture);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0 ? parsed : DefaultMaxLogLines;
    }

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

    // Decides whether a line of the given severity passes the log's current level filter.
    // This mirrors the SDK dispatcher's own gating so the docked log and the SDK agree on
    // what "Info" or "Warning" means.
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

    // Reads the selected level safely from any thread: the combo box may only be touched
    // on the UI thread, so marshal there when a background caller (e.g. a diagnostic
    // listener) asks whether a line should be logged.
    private PlccomMqttDiagnosticLevel CurrentDiagnosticLevel()
    {
        return Dispatcher.CheckAccess()
            ? SelectedDiagnosticLevel()
            : Dispatcher.Invoke(SelectedDiagnosticLevel);
    }

    // Best-effort severity for plain-text log lines that did not come with one. It keys
    // off the "DEBUG " prefix and a few tell-tale words so those lines still land in the
    // right level bucket; anything unrecognised is treated as Info.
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

        if (Contains(text, "timeout")
            || Contains(text, "not found")
            || Contains(text, "already connected"))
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

    // Enables exactly the buttons that make sense for the current connection state. While
    // an auto-reconnect is in progress we keep Disconnect available (so the operator can
    // give up) but leave Connect disabled, so the two never fight over the same client.
    private void SetConnected(bool connected)
    {
        bool reconnectInProgress = reconnecting && !connected;
        ConnectButton.IsEnabled = !connected && !reconnectInProgress;
        DisconnectButton.IsEnabled = connected || reconnectInProgress;
        PublishButton.IsEnabled = connected;
        DeleteRetainedButton.IsEnabled = connected;
        SubscribeButton.IsEnabled = connected;
        ReceiveOnceButton.IsEnabled = connected;
        UnsubscribeAllButton.IsEnabled = connected;
        RequestButton.IsEnabled = connected;
        UpdateStatusDot();
    }

    // Updates the header status pill text, marshalling to the UI thread so background
    // callers (connect task, SDK callbacks) can call it safely.
    private void SetStatus(string value)
    {
        Dispatcher.InvokeAsync(() => StatusText.Text = value);
    }

    // Re-labels every control for the current language. There is no .resx here on purpose:
    // the tiny Text(en, de) helper keeps both strings side by side, which is easy to read
    // and review for a two-language sample app. Called once at startup and on every toggle.
    private void ApplyLanguage()
    {
        LanguageButton.Content = german ? "EN" : "DE";
        ThemeButton.Content = dark ? Text("Light", "Hell") : Text("Dark", "Dunkel");
        CertificatesButton.Content = Text("Certificates", "Zertifikate");
        HelpButton.Content = Text("Help", "Hilfe");
        CopyLogButton.ToolTip = Text("Copy log", "Log kopieren");
        SaveLogButton.ToolTip = Text("Save log", "Log speichern");
        ClearLogButton.ToolTip = Text("Clear log", "Log leeren");
        OpenLogWindowButton.ToolTip = Text(
            "Opens the log output in an additional large window with live updates and a switchable auto-scroll.",
            "Oeffnet die Logausgabe zusaetzlich in einem grossen Fenster mit Live-Aktualisierung und abschaltbarem Auto-Scroll.");
        logWindow?.ApplyLanguage(german);
        ExitButton.Content = Text("Exit", "Beenden");
        HeaderSubtitle.Text = Text(
            "Standalone test client for connections, publish/subscribe, MQTT 5 comfort features and diagnostics",
            "Standalone-Testclient fuer Verbindungen, Publish/Subscribe, MQTT-5-Komfortfunktionen und Diagnose");
        LicenseGroup.Header = Text("License", "Lizenz");
        ApplyLicenseState();
        LicenseUserLabel.Text = Text("User", "Benutzer");
        LicenseSerialLabel.Text = Text("Serial", "Seriennummer");
        ConnectionGroup.Header = Text("Connection", "Verbindung");
        PublishGroup.Header = Text("Publish", "Senden");
        SubscribeGroup.Header = Text("Subscribe", "Abonnieren");
        RequestGroup.Header = Text("Request / Response", "Request / Response");
        RequestTopicLabel.Text = Text("Request Topic", "Request-Topic");
        ResponseTopicLabel.Text = Text("Response Topic", "Response-Topic");
        RequestPayloadLabel.Text = Text("Payload", "Payload");
        RequestInfoTitle.Text = Text("MQTT 5 request / response", "MQTT-5 Request/Response");
        RequestInfoText.Text = Text(
            "Publishes the payload to the request topic with a response topic and correlation data, then waits for the matching reply (5 s) and shows it in the log and the Messages tab. Use it to query a value on demand or to send a command and wait for its answer.",
            "Sendet den Payload an das Request-Topic mit Response-Topic und Correlation-Data, wartet dann auf die passende Antwort (5 s) und zeigt sie im Log und im Reiter Messages. Damit fragt man einen Wert bei Bedarf ab oder schickt ein Kommando und wartet auf dessen Antwort.");
        MessagesGroup.Header = Text("Messages", "Nachrichten");
        LogTitleText.Text = Text("Log output", "Logausgabe");
        EndpointLabel.Text = Text("Broker endpoint", "Broker-Endpunkt");
        ClientIdLabel.Text = Text("Client ID", "Client-ID");
        ProtocolLabel.Text = Text("MQTT version", "MQTT-Version");
        OptionsLabel.Text = Text("Session options", "Sitzungsoptionen");
        CleanStartBox.Content = Text("Clean start", "Clean Start");
        AutomaticReconnectBox.Content = Text("Auto reconnect", "Auto-Reconnect");
        SendClientCertificateLabel.Text = Text("Client certificate", "Client-Zertifikat");
        SendClientCertificateBox.Content = Text("Send client certificate", "Client-Zertifikat senden");
        ClientCertificatePasswordLabel.Text = Text("Client certificate password", "Client-Zertifikatspasswort");
        LastWillLabel.Text = Text("Last Will message", "Last-Will-Nachricht");
        WillBox.Content = Text("Enable Last Will", "Last Will aktivieren");
        WillSettingsButton.Content = Text("Configure", "Konfigurieren");
        UserLabel.Text = Text("Authentication user", "Auth-Benutzer");
        PasswordLabel.Text = Text("Authentication password", "Auth-Passwort");
        KeepAliveLabel.Text = Text("Keep alive interval (s)", "Keep-Alive-Intervall (s)");
        TopicAliasMaximumLabel.Text = Text("Topic alias limit", "Topic-Alias-Limit");
        ConnectTimeoutLabel.Text = Text("Connect timeout (ms)", "Connect-Timeout (ms)");
        OperationTimeoutLabel.Text = Text("Operation timeout (ms)", "Operation-Timeout (ms)");
        DiagnosticLevelLabel.Text = Text("Diagnostic level", "Diagnose-Level");
        MaxLinesLabel.Text = Text("Max. lines", "Max. Zeilen");
        UpdateDiagnosticLevelItems();
        SetFieldHelp(Text(
            "Full broker URI, for example mqtt://127.0.0.1:18830 or mqtts://host:18831. Use the assistant button to build TCP, TLS, WebSocket, or secure WebSocket endpoints.",
            "Vollstaendige Broker-URI, z.B. mqtt://127.0.0.1:18830 oder mqtts://host:18831. Mit der Schaltflaeche wird der Endpoint fuer TCP, TLS, WebSocket oder Secure WebSocket zusammengesetzt."), EndpointLabel, EndpointBox, EndpointAssistantButton);
        SetFieldHelp(Text(
            "MQTT client identifier used for this test connection. Keep it unique when several tools connect to the same broker.",
            "MQTT-Client-ID fuer diese Testverbindung. Bei mehreren Tools am selben Broker eindeutig halten."), ClientIdLabel, ClientIdBox);
        SetFieldHelp(Text(
            "Protocol version used for CONNECT. AUTO lets the client choose the preferred MQTT version.",
            "Protokollversion fuer CONNECT. AUTO laesst den Client die bevorzugte MQTT-Version auswaehlen."), ProtocolLabel, ProtocolBox);
        SetFieldHelp(Text(
            "Clean start controls session reuse; auto reconnect reconnects after retryable network interruptions.",
            "Clean Start steuert die Sitzungswiederverwendung; Auto-Reconnect verbindet nach wiederholbaren Netzwerkunterbrechungen neu."), OptionsLabel, CleanStartBox, AutomaticReconnectBox);
        SetFieldHelp(Text(
            "Enable this only for mTLS tests. The selected certificate comes from the client PKI store and is sent during the TLS handshake.",
            "Nur fuer mTLS-Tests aktivieren. Das ausgewaehlte Zertifikat kommt aus dem Client-PKI-Speicher und wird im TLS-Handshake gesendet."), SendClientCertificateLabel, SendClientCertificateBox, ClientCertificateAliasBox);
        SetFieldHelp(Text(
            "Password for the selected client certificate private key, if that certificate requires one.",
            "Passwort fuer den privaten Schluessel des ausgewaehlten Client-Zertifikats, falls dieses Zertifikat eines benoetigt."), ClientCertificatePasswordLabel, ClientCertificatePasswordBox);
        SetFieldHelp(Text(
            "Optional MQTT Last Will message that the broker publishes when the client disconnects unexpectedly.",
            "Optionale MQTT-Last-Will-Nachricht, die der Broker bei einem unerwarteten Client-Abbruch veroeffentlicht."), LastWillLabel, WillBox, WillSettingsButton);
        SetFieldHelp(Text(
            "User name sent in CONNECT when the broker requires authentication.",
            "Benutzername im CONNECT-Paket, wenn der Broker Authentifizierung verlangt."), UserLabel, UserBox);
        SetFieldHelp(Text(
            "Password sent in CONNECT. It is stored encrypted in this Windows user profile when saved by the tool.",
            "Passwort im CONNECT-Paket. Es wird beim Speichern durch das Tool verschluesselt in diesem Windows-Benutzerprofil abgelegt."), PasswordLabel, PasswordBox);
        SetFieldHelp(Text(
            "Keep-alive interval in seconds. The client sends PINGREQ packets when no other MQTT traffic is flowing.",
            "Keep-Alive-Intervall in Sekunden. Der Client sendet PINGREQ-Pakete, wenn kein anderer MQTT-Verkehr laeuft."), KeepAliveLabel, KeepAliveBox);
        SetFieldHelp(Text(
            "Maximum MQTT 5 topic aliases accepted for this connection.",
            "Maximale Anzahl von MQTT-5-Topic-Aliasen fuer diese Verbindung."), TopicAliasMaximumLabel, TopicAliasMaximumBox);
        SetFieldHelp(Text(
            "Maximum time to complete the TCP/TLS/MQTT CONNECT phase.",
            "Maximale Zeit fuer die TCP-/TLS-/MQTT-CONNECT-Phase."), ConnectTimeoutLabel, ConnectTimeoutBox);
        SetFieldHelp(Text(
            "Default timeout for MQTT operations such as publish, subscribe, unsubscribe, and request/response.",
            "Standard-Timeout fuer MQTT-Operationen wie Publish, Subscribe, Unsubscribe und Request/Response."), OperationTimeoutLabel, OperationTimeoutBox);
        DiagnosticLevelBox.ToolTip = Text(
            "Minimum diagnostic level shown in the log. Use Debug for detailed troubleshooting, Warning or Error for quieter logs, or Off to suppress SDK diagnostics.",
            "Mindestlevel fuer Diagnosemeldungen im Log. Debug zeigt viele Details, Warning oder Error reduziert die Ausgabe, Off unterdrueckt SDK-Diagnosen.");
        ConnectButton.Content = Text("Connect", "Verbinden");
        DisconnectButton.Content = Text("Disconnect", "Trennen");
        PublishButton.Content = Text("Publish", "Senden");
        PublishFormatLabel.Text = Text("Payload format", "Payload-Format");
        DeleteRetainedButton.Content = Text("Delete retained", "Retained loeschen");
        SubscribeButton.Content = Text("Subscribe", "Abonnieren");
        ReceiveOnceButton.Content = Text("Receive once", "Einmal empfangen");
        UnsubscribeAllButton.Content = Text("Unsubscribe all", "Alle abmelden");
        ClearMessagesButton.Content = Text("Clear messages", "Nachrichten leeren");
        RequestButton.Content = Text("Send request", "Request senden");
        RetainBox.Content = Text("Retain", "Retain");
        SetStatus(client != null && client.IsConnected ? Text("Connected", "Verbunden") : Text("Ready", "Bereit"));
        UpdateTitle();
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
            "Diese Angaben stammen aus Ihrer Lizenzinformation. Eine kostenlose Testlizenz kann auf der ");
        // "Downloadseite" as one word so it never breaks mid-word at a hyphen.
        string linkText = Text("download page", "Downloadseite");
        string suffix = Text(".", " erzeugt werden.");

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
            string message = PlccomMqttClientFactory.GetLicenceMessage();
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
                "Running this test client does not require a license key entry.",
                "Für die Ausführung dieses Test-Clients ist keine Lizenzschlüssel-Eingabe notwendig.")));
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

    // Swaps the whole colour palette between dark and light by overwriting the dynamic
    // resource brushes the XAML binds to. Values mirror the broker tool and the Java
    // reference palette so both tools look like one product. The log surface stays a
    // deep near-black in both themes because that reads best for a scrolling console.
    private void ApplyTheme()
    {
        if (dark)
        {
            SetBrush("WindowBrush", "#171D25");
            SetBrush("SurfaceBrush", "#171D25");
            SetBrush("SurfaceAltBrush", "#2B3440");
            SetBrush("InputBrush", "#2B3440");
            SetBrush("StrokeBrush", "#3A4452");
            SetBrush("TextBrush", "#E8ECF2");
            SetBrush("MutedTextBrush", "#B8C2CE");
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

        UpdateStatusDot();
        ThemeButton.Content = dark ? Text("Light", "Hell") : Text("Dark", "Dunkel");
        logWindow?.ApplyTheme(dark);
    }

    // Overwrites a named dynamic-resource brush with a colour parsed from a #RRGGBB string;
    // this is how ApplyTheme swaps the palette at runtime.
    private void SetBrush(string key, string hex)
    {
        Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    // Colours the little status pill dot: green when connected, amber while reconnecting,
    // and calm accent-blue when idle - an at-a-glance health indicator in the header.
    private void UpdateStatusDot()
    {
        bool connected = client != null && client.IsConnected;
        if (connected)
        {
            SetBrush("StatusDotBrush", dark ? "#4FB07C" : "#2E8B57");
            return;
        }

        if (reconnecting)
        {
            SetBrush("StatusDotBrush", dark ? "#D69E2E" : "#B7791F");
            return;
        }

        SetBrush("StatusDotBrush", dark ? "#3D7FC4" : "#1F61A8");
    }

    // Forces a specific theme/language/tab for the off-screen --screenshot capture in App,
    // so design screenshots are reproducible without touching the operator's real settings.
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

    // Puts the SDK assembly version into the window title bar and the footer, so a screenshot
    // or bug report always shows exactly which client library build is in use.
    private void UpdateTitle()
    {
        string version = typeof(PlccomMqttClient).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        Title = "PLCcom MQTT Client " + version;
        // Match the broker footer: full product-tool name plus version.
        VersionText.Text = "PLCcom MQTT Client Tool " + version;
    }

    // Assigns the same tooltip to a whole group of related controls (a label and its input),
    // so hovering anywhere on a field shows its help text.
    private static void SetFieldHelp(string helpText, params FrameworkElement[] elements)
    {
        foreach (FrameworkElement element in elements)
        {
            if (element != null)
            {
                element.ToolTip = helpText;
            }
        }
    }

    // The whole localisation mechanism: pick the German or English string. Small on
    // purpose - a two-language sample tool does not need a resource-file framework.
    private string Text(string en, string de)
    {
        return german ? de : en;
    }

    // Per-user settings live under %LOCALAPPDATA%\PLCcom\MQTT\ClientTool, with a POSIX
    // ~/.config fallback so the tool also behaves on non-Windows test hosts.
    private static string SettingsRootDirectory()
    {
        string baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            baseDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(baseDirectory, "PLCcom", "MQTT", "ClientTool");
    }

    // Full path of the settings file (settings.json in the per-user settings folder).
    private static string SettingsFilePath()
    {
        return Path.Combine(SettingsRootDirectory(), "settings.json");
    }

    // Folder that backs the client's PKI store (own/trusted/issuer/rejected certificates).
    private static string ClientPkiDirectory()
    {
        return Path.Combine(SettingsRootDirectory(), "pki");
    }

    // Refreshes the own-certificate drop-down from the PKI store on disk, preserving the
    // current pick. The SelectionChanged handler is detached while we rebuild the item
    // list so repopulating does not fire a spurious "user changed the alias" event.
    private void ReloadClientCertificateAliases(string selectedAlias)
    {
        string keepAlias = string.IsNullOrWhiteSpace(selectedAlias) ? clientCertificateAlias : selectedAlias;
        ClientCertificateAliasBox.SelectionChanged -= ClientCertificateAliasBox_SelectionChanged;
        ClientCertificateAliasBox.Items.Clear();
        foreach (string alias in LoadOwnCertificateAliases())
        {
            ClientCertificateAliasBox.Items.Add(alias);
        }

        SelectClientCertificateAlias(keepAlias);
        ClientCertificateAliasBox.SelectionChanged += ClientCertificateAliasBox_SelectionChanged;
    }

    // Lists the aliases of the client's own identity certificates (from both the public and
    // private folders), sorted and de-duplicated, for the client-certificate drop-down.
    private IReadOnlyList<string> LoadOwnCertificateAliases()
    {
        clientPkiStore.EnsureDirectories();
        SortedSet<string> aliases = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        AddAliases(aliases, clientPkiStore.OwnCertsDirectory);
        AddAliases(aliases, clientPkiStore.OwnPrivateDirectory);
        return aliases.ToList();
    }

    // Adds the file-name-without-extension of every certificate file in a directory to the
    // alias set (the alias is simply the file's base name in the PKI store convention).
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

    // Selects the given alias in the drop-down, matching an existing item if present or
    // otherwise showing the free-text value, so a stored alias survives even if its file is
    // temporarily missing.
    private void SelectClientCertificateAlias(string alias)
    {
        ClientCertificateAliasBox.SelectedItem = null;
        if (!string.IsNullOrWhiteSpace(alias))
        {
            foreach (object item in ClientCertificateAliasBox.Items)
            {
                string value = Convert.ToString(item, CultureInfo.InvariantCulture);
                if (string.Equals(value, alias, StringComparison.OrdinalIgnoreCase))
                {
                    ClientCertificateAliasBox.SelectedItem = item;
                    break;
                }
            }
        }

        clientCertificateAlias = SelectedClientCertificateAlias();
    }

    // The chosen own-certificate alias: the selected item, or the trimmed free-text entry
    // when the combo is editable and nothing is picked.
    private string SelectedClientCertificateAlias()
    {
        if (ClientCertificateAliasBox.SelectedItem is string selectedAlias)
        {
            return selectedAlias;
        }

        return (ClientCertificateAliasBox.Text ?? string.Empty).Trim();
    }

    // Passwords are never stored as plain text: DPAPI encrypts them for the current
    // Windows user, so the settings file is useless if copied to another account/machine.
    // A corrupt or foreign-account blob simply decrypts to empty (see UnprotectSetting).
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

    // Reverses ProtectSetting: DPAPI-decrypts a stored password blob back to text. A blob
    // that cannot be decrypted (foreign account, corruption) yields an empty string rather
    // than an exception, so a copied settings file still loads.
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

    // Fixed additional entropy mixed into the DPAPI protection - a constant salt that ties
    // the encryption to this specific tool.
    private static byte[] SettingsEntropy()
    {
        return Encoding.UTF8.GetBytes("PLCcom.Mqtt.SampleApplications.Client.Settings.v1");
    }
    // Same forgiving parse as ParseLong, clamped into int range for the int-typed options.
    private static int ParseInt(string value, int fallback)
    {
        long parsed = ParseLong(value, fallback);
        return parsed > int.MaxValue ? int.MaxValue : (int)parsed;
    }

    // Forgiving integer parse for the numeric text boxes: blanks, thousands dots and
    // stray spaces are tolerated, and anything still unparseable falls back to a safe
    // default rather than throwing in the middle of a connect/publish.
    private static long ParseLong(string value, long fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        string normalized = value.Trim().Replace(".", string.Empty).Replace(" ", string.Empty);
        return long.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
            ? parsed
            : fallback;
    }

    // Maps the publish QoS combo index (0/1/2) onto the builder's QoS methods.
    private static void ApplyPublishQos(PlccomMqttClientPublishBuilder builder, int selectedIndex)
    {
        switch (selectedIndex)
        {
            case 1:
                builder.WithQos1();
                break;
            case 2:
                builder.WithQos2();
                break;
            default:
                builder.WithQos0();
                break;
        }
    }

    // Maps the subscribe QoS combo index (0/1/2) onto the builder's QoS methods.
    private static void ApplySubscribeQos(PlccomMqttClientSubscribeBuilder builder, int selectedIndex)
    {
        switch (selectedIndex)
        {
            case 1:
                builder.WithQos1();
                break;
            case 2:
                builder.WithQos2();
                break;
            default:
                builder.WithQos0();
                break;
        }
    }


    // Maps the Last Will QoS index onto the will builder (defaults to QoS 1 for anything
    // other than an explicit 0 or 2).
    private static void ApplyWillQos(PlccomMqttClientWillBuilder builder, int selectedIndex)
    {
        switch (selectedIndex)
        {
            case 0:
                builder.WithQos0();
                break;
            case 2:
                builder.WithQos2();
                break;
            default:
                builder.WithQos1();
                break;
        }
    }

    // Guards a required topic field, throwing a localized "must not be empty" error naming
    // the field, so the publish/subscribe handlers report a friendly message.
    private void EnsureTopicName(string value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(fieldName + Text(" must not be empty.", " darf nicht leer sein."));
        }

        if (value.IndexOf('#') >= 0 || value.IndexOf('+') >= 0)
        {
            throw new InvalidOperationException(fieldName + Text(
                " must be an MQTT Topic Name. Wildcards '#' and '+' are only valid in Subscribe Topic Filters.",
                " muss ein MQTT Topic Name sein. Wildcards '#' und '+' sind nur in Subscribe Topic Filters erlaubt."));
        }
    }

    // Trims a string, returning null when it is blank - the "omit this optional property"
    // signal used throughout ApplyPublishMetadata.
    private static string TrimOrNull(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    // UTF-8 bytes of a trimmed string, or null when blank - used for optional binary
    // properties like correlation data.
    private static byte[] Utf8OrNull(string value)
    {
        string trimmed = TrimOrNull(value);
        return trimmed == null ? null : Encoding.UTF8.GetBytes(trimmed);
    }

    // Renders a message's MQTT 5 subscription identifiers as a comma-separated string (empty
    // when there are none) for the grid and the debug log.
    private static string FormatSubscriptionIdentifiers(PlccomMqttMessage message)
    {
        return message.SubscriptionIdentifiers == null || message.SubscriptionIdentifiers.Count == 0
            ? string.Empty
            : string.Join(", ", message.SubscriptionIdentifiers);
    }
    // Human-readable "QoS n" label for a combo index, used in the debug log lines.
    private static string QosLabel(int selectedIndex)
    {
        return selectedIndex == 1 ? "QoS 1" : selectedIndex == 2 ? "QoS 2" : "QoS 0";
    }

    // Turns any non-good SDK result into a thrown exception carrying the quality, result
    // code, message and original cause, so callers can just try/catch instead of checking
    // IsGood everywhere and the log gets one consistent failure line.
    private static void EnsureGood(OperationResult result, string action)
    {
        if (!result.IsGood)
        {
            throw new InvalidOperationException(action + " failed: " + result.Quality + " (" + result.ResultCode + "): " + result.Message, result.InnerException);
        }
    }

    // Flattens an exception and all its inner exceptions into one line, so the log shows
    // the real root cause (e.g. socket error behind a connect failure) instead of just
    // the top-level "connect failed".
    private static string FormatExceptionChain(Exception exception)
    {
        if (exception == null)
        {
            return string.Empty;
        }

        StringBuilder builder = new StringBuilder(exception.Message);
        Exception current = exception.InnerException;
        while (current != null)
        {
            builder.Append(" | inner: ").Append(current.Message);
            current = current.InnerException;
        }

        return builder.ToString();
    }
}

// Small modal helper that composes a valid endpoint URL (scheme, host, port, optional
// WebSocket path) from separate fields, so operators need not remember the exact URL
// syntax. It is built entirely in code and themed by copying the owner's resources.
internal sealed class EndpointAssistantDialog : Window
{
    private readonly ComboBox transportBox = new ComboBox();
    private readonly TextBox hostBox = new TextBox();
    private readonly TextBox portBox = new TextBox();
    private readonly TextBox pathBox = new TextBox();

    // Builds the small assistant UI in code and pre-fills it from the endpoint the operator
    // already had (see ApplyEndpoint), so opening it never loses their current value.
    internal EndpointAssistantDialog(Window owner, string endpoint)
    {
        Owner = owner;
        CopyThemeResources(owner);
        // Same PLCcom icon as the XAML windows; set in code because this dialog is built without XAML.
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/PLCcom.ico"));
        Title = "Endpoint Assistant";
        Width = 680;
        Height = 390;
        MinWidth = 620;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Background = BrushResource("WindowBrush");

        transportBox.Items.Add("TCP");
        transportBox.Items.Add("TLS");
        transportBox.Items.Add("WebSocket");
        transportBox.Items.Add("Secure WebSocket");
        transportBox.SelectionChanged += TransportBox_SelectionChanged;

        Grid form = new Grid { Margin = new Thickness(18) };
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 4; i++)
        {
            form.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        }

        AddRow(form, 0, "Transport / protocol", transportBox);
        AddRow(form, 1, "Host / IP address", hostBox);
        AddRow(form, 2, "TCP port", portBox);
        AddRow(form, 3, "WebSocket path", pathBox);

        Button applyButton = new Button { Content = "Apply", Width = 90, Margin = new Thickness(0, 10, 8, 0), IsDefault = true };
        Button cancelButton = new Button { Content = "Cancel", Width = 90, Margin = new Thickness(0, 10, 0, 0), IsCancel = true };
        applyButton.Click += ApplyButton_Click;

        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(applyButton);
        buttons.Children.Add(cancelButton);

        DockPanel root = new DockPanel { Margin = new Thickness(12), Background = BrushResource("WindowBrush") };
        Border panel = new Border
        {
            Background = BrushResource("SurfaceBrush"),
            BorderBrush = BrushResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            Child = form
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(panel);
        Content = root;

        ApplyEndpoint(endpoint);
    }

    internal string Endpoint { get; private set; }

    // Places one caption + control pair on a grid row (caption in column 0, control in 1).
    private void AddRow(Grid grid, int row, string label, Control control)
    {
        TextBlock text = new TextBlock
        {
            Text = label,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushResource("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(text, row);
        grid.Children.Add(text);

        control.MinHeight = 34;
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(control, row);
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
    }

    // Copies the main window's theme brushes into this code-built dialog so it inherits
    // the current light/dark palette without redefining every colour here.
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

    // Pre-fills the fields from the endpoint the operator already had. A malformed value
    // is not an error here - we simply fall back to sensible localhost TCP defaults.
    private void ApplyEndpoint(string endpoint)
    {
        try
        {
            PlccomMqttEndpoint parsed = PlccomMqttEndpoint.Parse(string.IsNullOrWhiteSpace(endpoint) ? "mqtt://127.0.0.1:1883" : endpoint);
            hostBox.Text = parsed.Host;
            portBox.Text = parsed.Port.ToString(CultureInfo.InvariantCulture);
            pathBox.Text = string.IsNullOrWhiteSpace(parsed.Path) ? "/mqtt" : parsed.Path;
            switch (parsed.Scheme)
            {
                case "mqtts":
                    transportBox.SelectedIndex = 1;
                    break;
                case "ws":
                    transportBox.SelectedIndex = 2;
                    break;
                case "wss":
                    transportBox.SelectedIndex = 3;
                    break;
                default:
                    transportBox.SelectedIndex = 0;
                    break;
            }

            UpdatePathBoxState();
        }
        catch
        {
            transportBox.SelectedIndex = 0;
            hostBox.Text = "127.0.0.1";
            portBox.Text = "1883";
            pathBox.Text = string.Empty;
            UpdatePathBoxState();
        }
    }

    // Re-evaluate the path field's enabled state whenever the transport changes.
    private void TransportBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdatePathBoxState();
    }

    // The path field only makes sense for WebSocket transports; for TCP/TLS it is disabled
    // and cleared, so the assembled URL never carries a meaningless path.
    private void UpdatePathBoxState()
    {
        bool webSocketTransport = transportBox.SelectedIndex == 2 || transportBox.SelectedIndex == 3;
        pathBox.IsEnabled = webSocketTransport;
        pathBox.IsReadOnly = !webSocketTransport;
        pathBox.ToolTip = webSocketTransport
            ? "Path used for WebSocket endpoints, for example /mqtt."
            : "TCP and TLS endpoints do not use a WebSocket path.";

        if (webSocketTransport)
        {
            if (string.IsNullOrWhiteSpace(pathBox.Text))
            {
                pathBox.Text = "/mqtt";
            }
        }
        else
        {
            pathBox.Text = string.Empty;
        }
    }

    // Assembles the endpoint URL from the fields: scheme from the transport, host/port with
    // sensible fallbacks, and a leading-slash-normalised path for the WebSocket schemes only.
    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        string scheme;
        switch (transportBox.SelectedIndex)
        {
            case 1:
                scheme = "mqtts";
                break;
            case 2:
                scheme = "ws";
                break;
            case 3:
                scheme = "wss";
                break;
            default:
                scheme = "mqtt";
                break;
        }

        string host = string.IsNullOrWhiteSpace(hostBox.Text) ? "127.0.0.1" : hostBox.Text.Trim();
        string port = string.IsNullOrWhiteSpace(portBox.Text) ? DefaultPort(scheme).ToString(CultureInfo.InvariantCulture) : portBox.Text.Trim();
        string path = pathBox.Text.Trim();
        if (scheme == "ws" || scheme == "wss")
        {
            if (!path.StartsWith("/", StringComparison.Ordinal))
            {
                path = "/" + path;
            }

            Endpoint = scheme + "://" + host + ":" + port + path;
        }
        else
        {
            Endpoint = scheme + "://" + host + ":" + port;
        }

        DialogResult = true;
    }

    // The conventional default port for each scheme, used when the operator leaves the port
    // field empty (1883 mqtt, 8883 mqtts, 80 ws, 443 wss).
    private static int DefaultPort(string scheme)
    {
        switch (scheme)
        {
            case "mqtts":
                return 8883;
            case "ws":
                return 80;
            case "wss":
                return 443;
            default:
                return 1883;
        }
    }
}

// Plain data record of everything the tool remembers between runs, serialised to
// settings.json. Property defaults double as the tool's fresh-start defaults, and the
// two password properties hold DPAPI-protected blobs, never plain text.
internal sealed class ClientToolSettings
{
    public bool German { get; set; }

    public bool Dark { get; set; } = true;

    public string LicenseUser { get; set; } = string.Empty;

    public string LicenseSerial { get; set; } = string.Empty;

    public string Endpoint { get; set; } = "mqtt://127.0.0.1:1883";

    public string ClientId { get; set; } = "plccom-mqtt-client";

    public int ProtocolIndex { get; set; }

    public bool CleanStart { get; set; } = true;

    public bool AutomaticReconnect { get; set; } = true;

    public bool SendClientCertificate { get; set; }

    public string ClientCertificatePath { get; set; }

    public string ClientCertificateAlias { get; set; } = string.Empty;

    public bool WillEnabled { get; set; }

    public string WillTopic { get; set; } = "plccom/tool/client/status";

    public string WillPayload { get; set; } = "Client disconnected unexpectedly";

    public int WillQosIndex { get; set; } = 1;

    public bool WillRetain { get; set; }

    public long WillDelaySeconds { get; set; }

    public long WillExpirySeconds { get; set; }

    public string WillContentType { get; set; } = "text/plain";

    public string UserName { get; set; } = string.Empty;

    public string PasswordProtected { get; set; }

    public string ClientCertificatePasswordProtected { get; set; }

    public long KeepAliveSeconds { get; set; } = 60L;

    public long TopicAliasMaximum { get; set; } = 8L;

    public long ConnectTimeoutMillis { get; set; } = 10000L;

    public long OperationTimeoutMillis { get; set; } = 10000L;

    public string DiagnosticLevel { get; set; } = PlccomMqttDiagnosticLevel.Info.ToString();

    public int MaxLogLines { get; set; } = 5000;

    public string PublishTopic { get; set; } = "plccom/tool/client/demo";

    public string PublishPayload { get; set; } = "Hello from PLCcom MQTT Client Tool";

    public string PublishFormat { get; set; } = "Plaintext";

    public int PublishQosIndex { get; set; }

    public bool PublishRetain { get; set; }

    public string PublishContentType { get; set; } = "text/plain";

    public long PublishExpirySeconds { get; set; }

    public string PublishResponseTopic { get; set; } = string.Empty;

    public string PublishCorrelationData { get; set; } = string.Empty;

    public string PublishUserPropertyName { get; set; } = string.Empty;

    public string PublishUserPropertyValue { get; set; } = string.Empty;

    public string SubscribeTopic { get; set; } = "plccom/tool/client/#";

    public int SubscribeQosIndex { get; set; }

    public bool SharedSubscription { get; set; }

    public string SharedGroup { get; set; } = "tool-workers";

    public long ReceiveTimeoutMillis { get; set; } = 1000L;

    public bool NoLocal { get; set; }

    public bool RetainAsPublished { get; set; }

    public int RetainHandlingIndex { get; set; }

    public bool SubscriptionIdentifier { get; set; }

    public long SubscriptionIdentifierValue { get; set; } = 1L;

    public string RequestTopic { get; set; } = "request/plccom";

    public string ResponseTopic { get; set; } = "response/plccom/wpf";

    public string RequestPayload { get; set; } = "read";
}

// Modal editor for the MQTT Last Will (topic, payload, QoS, retain and the MQTT 5
// will-delay / expiry / content-type). Its results are read back by the caller only
// when the dialog is accepted, and applied to the client the next time it connects.
internal sealed class WillSettingsDialog : Window
{
    private readonly TextBox topicBox = new TextBox();
    private readonly TextBox payloadBox = new TextBox();
    private readonly ComboBox qosBox = new ComboBox();
    private readonly CheckBox retainBox = new CheckBox();
    private readonly TextBox delayBox = new TextBox();
    private readonly TextBox expiryBox = new TextBox();
    private readonly TextBox contentTypeBox = new TextBox();
    private readonly bool german;

    // Seeds every editor field from the caller's current will values, then builds the UI.
    // The dialog only writes its results back to the public properties on Apply, so the
    // caller keeps its old values if the operator cancels.
    internal WillSettingsDialog(Window owner, bool german, string topic, string payload, int qosIndex, bool retain, long delaySeconds, long expirySeconds, string contentType)
    {
        this.german = german;
        Owner = owner;
        CopyThemeResources(owner);
        // Same PLCcom icon as the XAML windows; set in code because this dialog is built without XAML.
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/PLCcom.ico"));
        Title = Text("Last Will / Testament", "Last Will / Testament");
        Width = 920;
        Height = 620;
        MinWidth = 820;
        MinHeight = 560;
        Background = BrushResource("WindowBrush");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        topicBox.Text = topic;
        payloadBox.Text = payload;
        payloadBox.AcceptsReturn = true;
        payloadBox.TextWrapping = TextWrapping.Wrap;
        payloadBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        payloadBox.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        payloadBox.VerticalContentAlignment = VerticalAlignment.Top;
        payloadBox.TextAlignment = TextAlignment.Left;
        payloadBox.MinHeight = 160;
        qosBox.Items.Add("QoS 0");
        qosBox.Items.Add("QoS 1");
        qosBox.Items.Add("QoS 2");
        qosBox.SelectedIndex = qosIndex < 0 || qosIndex > 2 ? 1 : qosIndex;
        retainBox.Content = Text("Retain last will", "Testament behalten");
        retainBox.IsChecked = retain;
        delayBox.Text = delaySeconds.ToString(CultureInfo.InvariantCulture);
        expiryBox.Text = expirySeconds.ToString(CultureInfo.InvariantCulture);
        contentTypeBox.Text = contentType ?? "text/plain";

        BuildUi();
    }

    internal string Topic { get; private set; }

    internal string Payload { get; private set; }

    internal int QosIndex { get; private set; }

    internal bool Retain { get; private set; }

    internal long DelaySeconds { get; private set; }

    internal long ExpirySeconds { get; private set; }

    internal string ContentType { get; private set; }

    // Lays the dialog out entirely in code: a two-column form (basic will fields on the
    // left, MQTT 5 will properties on the right), a scroll viewer around it, and a bottom
    // button bar with Apply/Cancel. Built in code rather than XAML so the dialog can be
    // themed by copying the owner's brushes.
    private void BuildUi()
    {
        DockPanel root = new DockPanel { Background = BrushResource("WindowBrush") };

        Grid form = new Grid { Margin = new Thickness(22, 22, 22, 8), Background = BrushResource("WindowBrush") };
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 4; i++)
        {
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        AddRow(
            form,
            0,
            0,
            Text("Last Will topic", "Last-Will Topic"),
            Text("Topic that the broker publishes when this client disappears unexpectedly.", "Topic, auf dem der Broker das Testament bei ungeplantem Verbindungsverlust veroeffentlicht."),
            topicBox);
        AddRow(
            form,
            1,
            0,
            Text("Last Will payload", "Last-Will Payload"),
            Text("Message body of the testament. Use a compact status text or JSON payload.", "Nachrichteninhalt des Testaments. Sinnvoll sind kompakte Status-Texte oder JSON."),
            payloadBox,
            true);
        AddRow(
            form,
            2,
            0,
            Text("Last Will QoS", "Last-Will QoS"),
            Text("Delivery quality used by the broker when it publishes the testament.", "Zustellqualitaet, die der Broker beim Senden des Testaments verwendet."),
            qosBox);
        AddRow(
            form,
            3,
            0,
            Text("Retain flag", "Retain-Flag"),
            Text("Stores the testament as the last known state on the broker.", "Speichert das Testament beim Broker als letzten bekannten Zustand."),
            retainBox);

        AddRow(
            form,
            0,
            3,
            Text("Will delay (s)", "Will Delay (s)"),
            Text("MQTT 5 delay before the broker publishes the testament.", "MQTT-5-Verzoegerung, bevor der Broker das Testament veroeffentlicht."),
            delayBox);
        AddRow(
            form,
            1,
            3,
            Text("Message expiry (s)", "Message Expiry (s)"),
            Text("Lifetime of the testament message after publication. 0 disables the property.", "Lebensdauer der Testament-Nachricht nach dem Senden. 0 deaktiviert die Eigenschaft."),
            expiryBox);
        AddRow(
            form,
            2,
            3,
            Text("Content type", "Content Type"),
            Text("MQTT 5 hint for receivers, for example text/plain or application/json.", "MQTT-5-Hinweis fuer Empfaenger, z.B. text/plain oder application/json."),
            contentTypeBox);

        Border buttonBar = new Border
        {
            Background = BrushResource("SurfaceBrush"),
            BorderBrush = BrushResource("StrokeBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(22, 12, 22, 18)
        };
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button applyButton = new Button { Content = Text("Apply", "Uebernehmen"), Width = 132, MinHeight = 36, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
        Button cancelButton = new Button { Content = Text("Cancel", "Abbrechen"), Width = 132, MinHeight = 36, IsCancel = true };
        applyButton.Click += ApplyButton_Click;
        buttons.Children.Add(applyButton);
        buttons.Children.Add(cancelButton);
        buttonBar.Child = buttons;
        DockPanel.SetDock(buttonBar, Dock.Bottom);
        root.Children.Add(buttonBar);

        ScrollViewer scroller = new ScrollViewer
        {
            Content = form,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false
        };
        root.Children.Add(scroller);
        Content = root;
    }

    // Adds one labelled field to the form grid: a bold caption with a muted help line above/
    // beside the control, wiring the same help text as a tooltip. 'editor' switches the row
    // to the taller, top-aligned layout used by the multi-line payload box.
    private void AddRow(Grid grid, int row, int column, string label, string description, Control control, bool editor = false)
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
        control.MinHeight = editor ? 160 : 34;
        control.VerticalAlignment = editor ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        control.ToolTip = description;
        if (control is TextBox textBox)
        {
            textBox.TextAlignment = TextAlignment.Left;
            textBox.VerticalContentAlignment = editor ? VerticalAlignment.Top : VerticalAlignment.Center;
        }

        Grid.SetRow(labelPanel, row);
        Grid.SetColumn(labelPanel, column);
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column + 1);
        grid.Children.Add(labelPanel);
        grid.Children.Add(control);
    }

    // Copies the editor fields into the public result properties and accepts the dialog.
    // There is no validation here - the caller/SDK validate on the next connect, so the
    // operator can save a partial will and refine it later.
    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        Topic = topicBox.Text.Trim();
        Payload = payloadBox.Text;
        QosIndex = qosBox.SelectedIndex;
        Retain = retainBox.IsChecked == true;
        DelaySeconds = ParseDialogLong(delayBox.Text, 0L);
        ExpirySeconds = ParseDialogLong(expiryBox.Text, 0L);
        ContentType = contentTypeBox.Text.Trim();
        DialogResult = true;
    }

    // Assigns one tooltip to several controls at once (label + input); kept alongside the
    // dialog for symmetry with the main window helper.
    private static void SetFieldHelp(string helpText, params FrameworkElement[] elements)
    {
        foreach (FrameworkElement element in elements)
        {
            if (element != null)
            {
                element.ToolTip = helpText;
            }
        }
    }

    // German/English string picker, local to the dialog (mirrors the main window's helper).
    private string Text(string en, string de)
    {
        return german ? de : en;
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

    // Forgiving long parse for the delay/expiry fields, defaulting when not a valid number.
    private static long ParseDialogLong(string value, long fallback)
    {
        return long.TryParse((value ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
            ? parsed
            : fallback;
    }
}
// Tiny adapter that lets the window register a plain delegate as an SDK diagnostic
// listener: the SDK calls OnDiagnosticEvent, we forward straight to AppendDiagnostic.
internal sealed class UiDiagnosticListener : IPlccomMqttDiagnosticListener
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

// One row in the received-messages grid - an immutable snapshot of a delivery.
internal sealed record MessageRow(string Time, string Topic, string Qos, bool Retain, string Payload, string ContentType, string SubscriptionIdentifiers);

// Outcome of a background connect attempt: either a Result or an Error, never both.
internal sealed record ConnectAttempt(PlccomMqttConnectResult Result, Exception Error)
{
    public bool Success => Error == null;
}












