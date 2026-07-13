using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PLCcom.Mqtt.Pki;

namespace PLCcom.Mqtt.SampleApplications.Client;

// A visual front-end for the on-disk PKI store: it lists the certificates in each store
// folder (own, trusted, rejected, incoming), shows their status and details, and lets the
// operator move a certificate between trust states or delete it. All the actual crypto and
// folder layout live in PlccomMqttPkiStore; this window only presents and rearranges files.
internal partial class CertificateManagerWindow : Window
{
    // File extensions we recognise as certificates when scanning the store folders.
    private static readonly string[] CertificateExtensions =
        { ".der", ".cer", ".cert", ".crt", ".pem", ".pfx", ".p12" };

    private readonly PlccomMqttPkiStore pkiStore;
    private readonly bool german;
    private readonly bool dark;
    private readonly ObservableCollection<CertificateRow> rows = new ObservableCollection<CertificateRow>();

    internal CertificateManagerWindow(PlccomMqttPkiStore pkiStore, bool german, bool dark)
    {
        this.pkiStore = pkiStore;
        this.german = german;
        this.dark = dark;
        InitializeComponent();
        CertificateGrid.ItemsSource = rows;
        ApplyTheme();
        ApplyLanguage();
        LoadEntries();
    }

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
            SetBrush("SecondaryBrush", "#2E3742");
            SetBrush("SecondaryBorderBrush", "#434E5C");
            SetBrush("SuccessBrush", "#4FB07C");
            SetBrush("DangerBrush", "#D86B5E");
            SetBrush("GridHeaderBrush", "#2B3440");
            SetBrush("AltRowBrush", "#252D38");
            SetBrush("GridLineBrush", "#333D49");
            SetBrush("RowErrorBrush", "#3A2A2C");
            SetBrush("RowExpiredBrush", "#35301F");
            SetBrush("RowRejectedBrush", "#33262A");
            SetBrush("RowTrustedBrush", "#26332B");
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
            SetBrush("SecondaryBrush", "#EAEFF4");
            SetBrush("SecondaryBorderBrush", "#C3CDD7");
            SetBrush("SuccessBrush", "#2E8B57");
            SetBrush("DangerBrush", "#C44A3E");
            SetBrush("GridHeaderBrush", "#EAEFF4");
            SetBrush("AltRowBrush", "#F6F9FB");
            SetBrush("GridLineBrush", "#E2E8EE");
            SetBrush("RowErrorBrush", "#FBE9E7");
            SetBrush("RowExpiredBrush", "#FFF6DF");
            SetBrush("RowRejectedBrush", "#FDEEEE");
            SetBrush("RowTrustedBrush", "#EEF6EF");
        }
    }

    private void SetBrush(string key, string hex)
    {
        Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    private void ApplyLanguage()
    {
        Title = Text("Certificate manager", "Zertifikatsverwaltung");
        TitleText.Text = Text("Client PKI store", "Client-PKI-Speicher");
        PathText.Text = pkiStore.BaseDirectory;
        DetailsHeader.Text = Text("Certificate details", "Zertifikatsdetails");
        OpenPkiButton.Content = Text("Open PKI folder", "PKI-Ordner oeffnen");
        RefreshButton.Content = Text("Refresh", "Aktualisieren");
        TrustButton.Content = Text("Trust", "Vertrauen");
        IssuerButton.Content = Text("Trust as issuer", "Als Aussteller");
        RejectButton.Content = Text("Reject", "Ablehnen");
        DeleteButton.Content = Text("Delete", "Loeschen");
        CloseButton.Content = Text("Close", "Schliessen");
        CertificateGrid.Columns[0].Header = Text("Store", "Speicher");
        CertificateGrid.Columns[1].Header = Text("Status", "Status");
        CertificateGrid.Columns[2].Header = Text("File", "Datei");
        CertificateGrid.Columns[3].Header = Text("Subject", "Inhaber");
        CertificateGrid.Columns[4].Header = Text("Issuer", "Aussteller");
        CertificateGrid.Columns[5].Header = Text("Valid to", "Gueltig bis");
        DetailsBox.Text = Text(
            "Select a certificate to see its details.",
            "Zertifikat auswaehlen, um die Details zu sehen.");
    }

    // Rebuilds the whole grid from disk. Cheap and always correct - every action that
    // changes the store just calls this again rather than trying to patch individual rows.
    private void LoadEntries()
    {
        pkiStore.EnsureDirectories();
        rows.Clear();
        AddEntries("Own", pkiStore.OwnCertsDirectory);
        AddEntries("Trusted", pkiStore.TrustedCertsDirectory);
        AddEntries("Issuers", pkiStore.IssuerCertsDirectory);
        AddEntries("Rejected", pkiStore.RejectedCertsDirectory);
        UpdateCounts();
        UpdateSelectionState();
    }

    private void AddEntries(string storeName, string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (string filePath in Directory.GetFiles(directory).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            if (!HasCertificateExtension(filePath))
            {
                continue;
            }

            // A file that fails to parse still gets a row (as an error), so the operator
            // can see and delete a broken/foreign file instead of it silently vanishing.
            try
            {
                X509Certificate2 certificate = LoadCertificate(filePath);
                rows.Add(CertificateRow.Create(storeName, filePath, certificate, StoreDisplay(storeName), StatusDisplay(certificate)));
            }
            catch (Exception ex)
            {
                rows.Add(CertificateRow.Error(storeName, filePath, StoreDisplay(storeName), Text("Load error", "Ladefehler"), ex.Message));
            }
        }
    }

    private void UpdateCounts()
    {
        int own = rows.Count(row => row.StoreName == "Own");
        int trusted = rows.Count(row => row.StoreName == "Trusted");
        int issuers = rows.Count(row => row.StoreName == "Issuers");
        int rejected = rows.Count(row => row.StoreName == "Rejected");
        CountsText.Text = string.Format(
            CultureInfo.InvariantCulture,
            Text("Own: {0}     Trusted: {1}     Issuers: {2}     Rejected: {3}",
                 "Eigene: {0}     Vertraut: {1}     Aussteller: {2}     Abgelehnt: {3}"),
            own, trusted, issuers, rejected);
        CountsText.Foreground = (Brush)Resources[rejected > 0 ? "DangerBrush" : "SuccessBrush"];
    }

    private void CertificateGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectionState();
    }

    // Enables only the trust actions that make sense for the selected row: you can trust a
    // rejected cert, mark a foreign cert as an issuer, or reject an incoming/trusted one,
    // but you never re-classify your own identity certificates. Any row can be deleted.
    private void UpdateSelectionState()
    {
        CertificateRow row = CertificateGrid.SelectedItem as CertificateRow;
        bool hasCertificate = row != null && row.Certificate != null;
        TrustButton.IsEnabled = hasCertificate && row.StoreName == "Rejected";
        IssuerButton.IsEnabled = hasCertificate && row.StoreName != "Issuers" && row.StoreName != "Own";
        RejectButton.IsEnabled = hasCertificate && row.StoreName != "Rejected" && row.StoreName != "Own";
        DeleteButton.IsEnabled = row != null;
        DetailsBox.Text = row == null
            ? Text("Select a certificate to see its details.", "Zertifikat auswaehlen, um die Details zu sehen.")
            : BuildDetails(row);
    }

    private string BuildDetails(CertificateRow row)
    {
        StringBuilder builder = new StringBuilder();
        builder.AppendLine(Text("Store:", "Speicher:") + " " + row.Store);
        builder.AppendLine(Text("Status:", "Status:") + " " + row.Status);
        builder.AppendLine(Text("File:", "Datei:") + " " + row.FilePath);
        if (row.Certificate == null)
        {
            builder.AppendLine(Text("Load error:", "Ladefehler:") + " " + row.LoadError);
            return builder.ToString();
        }

        X509Certificate2 certificate = row.Certificate;
        builder.AppendLine(Text("Subject:", "Inhaber:") + " " + certificate.Subject);
        builder.AppendLine(Text("Issuer:", "Aussteller:") + " " + certificate.Issuer);
        builder.AppendLine(Text("Thumbprint:", "Fingerabdruck:") + " " + certificate.Thumbprint);
        builder.AppendLine(Text("Serial:", "Seriennummer:") + " " + certificate.SerialNumber);
        builder.AppendLine(Text("Valid from:", "Gueltig ab:") + " " + certificate.NotBefore.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        builder.AppendLine(Text("Valid to:", "Gueltig bis:") + " " + certificate.NotAfter.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        builder.AppendLine(Text("Private key:", "Privater Schluessel:") + " "
            + (certificate.HasPrivateKey ? Text("yes", "ja") : Text("no", "nein")));
        return builder.ToString();
    }

    private void TrustButton_Click(object sender, RoutedEventArgs e)
    {
        MoveSelected(store => pkiStore.StoreTrustedCertificate(store), pkiStore.TrustedCertsDirectory, Text("trusted", "Vertraut"));
    }

    private void IssuerButton_Click(object sender, RoutedEventArgs e)
    {
        MoveSelected(store => pkiStore.StoreIssuerCertificate(store), pkiStore.IssuerCertsDirectory, Text("issuers", "Aussteller"));
    }

    private void RejectButton_Click(object sender, RoutedEventArgs e)
    {
        MoveSelected(store => pkiStore.StoreRejectedCertificate(store), pkiStore.RejectedCertsDirectory, Text("rejected", "Abgelehnt"));
    }

    private void MoveSelected(Func<X509Certificate2, string> store, string targetDirectory, string targetLabel)
    {
        CertificateRow row = CertificateGrid.SelectedItem as CertificateRow;
        if (row == null || row.Certificate == null)
        {
            return;
        }

        try
        {
            string path = store(row.Certificate);
            DeleteSourceFileIfInsidePki(row.FilePath, targetDirectory);
            LoadEntries();
            SelectByFile(path);
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        CertificateRow row = CertificateGrid.SelectedItem as CertificateRow;
        if (row == null)
        {
            return;
        }

        MessageBoxResult answer = MessageBox.Show(
            this,
            Text("Delete this certificate file?", "Diese Zertifikatsdatei loeschen?") + Environment.NewLine + row.FilePath,
            Title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            DeleteMatchingOwnPrivateMaterial(row);
            DeleteSourceFileIfInsidePki(row.FilePath, null);
            LoadEntries();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        LoadEntries();
    }

    private void OpenPkiButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            pkiStore.EnsureDirectories();
            Process.Start(new ProcessStartInfo(pkiStore.BaseDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void SelectByFile(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        CertificateRow match = rows.FirstOrDefault(row =>
            string.Equals(Path.GetFullPath(row.FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            CertificateGrid.SelectedItem = match;
            CertificateGrid.ScrollIntoView(match);
        }
    }

    // When deleting an own identity certificate, also remove its matching private-key
    // files (same alias, key extensions) so a lonely private key is never left behind.
    private void DeleteMatchingOwnPrivateMaterial(CertificateRow row)
    {
        if (row.StoreName != "Own")
        {
            return;
        }

        string alias = Path.GetFileNameWithoutExtension(row.FilePath);
        if (string.IsNullOrWhiteSpace(alias))
        {
            return;
        }

        foreach (string extension in new[] { ".pem", ".key", ".der", ".pfx", ".p12" })
        {
            string privateFile = Path.Combine(pkiStore.OwnPrivateDirectory, alias + extension);
            if (File.Exists(privateFile))
            {
                DeleteSourceFileIfInsidePki(privateFile, null);
            }
        }
    }

    // Deletes the original file after a move/delete, but only after proving it really lives
    // inside the PKI store - a safety net against a crafted path ever deleting something
    // elsewhere on disk. When a target directory is given, a file already there is kept
    // (the "move" was into its own folder, so there is nothing to clean up).
    private void DeleteSourceFileIfInsidePki(string filePath, string targetDirectory)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        string fullPath = Path.GetFullPath(filePath);
        string basePath = Path.GetFullPath(pkiStore.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(basePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                Text("Refusing to delete a file outside the PKI store: ", "Datei ausserhalb des PKI-Speichers wird nicht geloescht: ") + fullPath);
        }

        if (!string.IsNullOrWhiteSpace(targetDirectory))
        {
            string sourceDirectory = Path.GetFullPath(Path.GetDirectoryName(fullPath)).TrimEnd(Path.DirectorySeparatorChar);
            string normalizedTarget = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(sourceDirectory, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        File.Delete(fullPath);
    }

    private void ShowError(Exception ex)
    {
        MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Exclamation);
    }

    private string StoreDisplay(string storeName)
    {
        switch (storeName)
        {
            case "Own":
                return Text("Own", "Eigene");
            case "Trusted":
                return Text("Trusted", "Vertraut");
            case "Issuers":
                return Text("Issuers", "Aussteller");
            case "Rejected":
                return Text("Rejected", "Abgelehnt");
            default:
                return storeName;
        }
    }

    private string StatusDisplay(X509Certificate2 certificate)
    {
        if (certificate == null)
        {
            return Text("Load error", "Ladefehler");
        }

        if (DateTime.Now < certificate.NotBefore)
        {
            return Text("Not yet valid", "Noch nicht gueltig");
        }

        if (DateTime.Now > certificate.NotAfter)
        {
            return Text("Expired", "Abgelaufen");
        }

        return Text("Valid", "Gueltig");
    }

    private string Text(string en, string de)
    {
        return german ? de : en;
    }

    private static bool HasCertificateExtension(string path)
    {
        string extension = Path.GetExtension(path);
        return CertificateExtensions.Any(candidate => string.Equals(candidate, extension, StringComparison.OrdinalIgnoreCase));
    }

    // Loads a certificate by file kind: PKCS#12 containers (.pfx/.p12) go through the
    // PKCS#12 loader with a null password (the store keeps its own certs unprotected),
    // everything else is a plain DER/PEM certificate file.
    private static X509Certificate2 LoadCertificate(string path)
    {
        string extension = Path.GetExtension(path);
        if (string.Equals(extension, ".pfx", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".p12", StringComparison.OrdinalIgnoreCase))
        {
#if NETFRAMEWORK
            return new X509Certificate2(path, (string)null, X509KeyStorageFlags.DefaultKeySet);
#else
            return X509CertificateLoader.LoadPkcs12FromFile(path, null, X509KeyStorageFlags.DefaultKeySet);
#endif
        }

#if NETFRAMEWORK
        return new X509Certificate2(path);
#else
        return X509CertificateLoader.LoadCertificateFromFile(path);
#endif
    }

    // One grid row. Besides the raw fields it exposes display-only helpers (File, Subject,
    // ValidTo) and a Tint key the row style binds to for status colouring (error/expired/
    // rejected/trusted/normal).
    private sealed class CertificateRow
    {
        public string StoreName { get; private set; }

        public string FilePath { get; private set; }

        public X509Certificate2 Certificate { get; private set; }

        public string LoadError { get; private set; }

        public string Store { get; private set; }

        public string Status { get; private set; }

        public string File => Path.GetFileName(FilePath);

        public string Subject => Certificate == null ? "<not loaded>" : Certificate.Subject;

        public string Issuer => Certificate == null ? string.Empty : Certificate.Issuer;

        public string ValidTo => Certificate == null
            ? string.Empty
            : Certificate.NotAfter.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public string Tint
        {
            get
            {
                if (Certificate == null)
                {
                    return "Error";
                }

                if (DateTime.Now < Certificate.NotBefore || DateTime.Now > Certificate.NotAfter)
                {
                    return "Expired";
                }

                if (StoreName == "Rejected")
                {
                    return "Rejected";
                }

                if (StoreName == "Trusted" || StoreName == "Issuers")
                {
                    return "Trusted";
                }

                return "Normal";
            }
        }

        public static CertificateRow Create(string storeName, string filePath, X509Certificate2 certificate, string store, string status)
        {
            return new CertificateRow
            {
                StoreName = storeName,
                FilePath = filePath,
                Certificate = certificate,
                Store = store,
                Status = status
            };
        }

        public static CertificateRow Error(string storeName, string filePath, string store, string status, string loadError)
        {
            return new CertificateRow
            {
                StoreName = storeName,
                FilePath = filePath,
                Certificate = null,
                Store = store,
                Status = status,
                LoadError = loadError
            };
        }
    }
}
