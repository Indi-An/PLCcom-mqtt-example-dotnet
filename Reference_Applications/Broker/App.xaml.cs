using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PLCcom.Mqtt.Pki;

namespace PLCcom.Mqtt.SampleApplications.Broker;

// Application entry point. Besides the normal interactive launch it understands two
// headless modes used by the build/CI: "--smoke" just constructs and closes the main
// window to prove it starts, and "--screenshot <path>" renders a window off-screen to a
// PNG (with --light/--german/--tab/--cert/--logwindow variants) for reproducible shots.
internal partial class App
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Smoke mode: prove the window builds without throwing, then exit cleanly.
        if (e.Args.Any(value => value == "--smoke"))
        {
            MainWindow window = new MainWindow();
            window.Close();
            Shutdown(0);
            return;
        }

        string screenshot = GetArgValue(e.Args, "--screenshot");
        if (screenshot != null)
        {
            CaptureScreenshot(e.Args, screenshot);
            return;
        }

        // Last-resort safety net for the interactive tool: a stray exception on the UI
        // thread or an unobserved background task must never crash the tool with an
        // unhandled-exception dialog. Wired only for the normal launch, so smoke/screenshot
        // runs still surface failures through their exit code.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "PLCcom MQTT Broker Tool", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
    {
        // Observe it so it does not escalate; background faults are already reflected in the log.
        e.SetObserved();
    }

    // Renders the main window into a PNG file and exits. Used for design smoke
    // checks; supports --light, --german and --tab <index>. The window is shown
    // off-screen so nothing appears on the desktop.
    private void CaptureScreenshot(string[] args, string path)
    {
        bool dark = !args.Contains("--light");
        bool german = args.Contains("--german");
        int tab = TryParseTab(args);

        Window window;
        if (args.Contains("--cert"))
        {
            string pki = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PLCcom", "MQTT", "BrokerTool", "pki");
            window = new CertificateManagerWindow(new PlccomMqttPkiStore(pki), german, dark);
        }
        else if (args.Contains("--logwindow"))
        {
            string sample = string.Join(Environment.NewLine,
                "12:00:00.001  MQTT broker started. listeners=tcp://127.0.0.1:1883.",
                "12:00:00.120  MQTT broker accepted client connection. clientId=sample-client.",
                "12:00:00.245  DEBUG payload (5 bytes): hello") + Environment.NewLine;
            window = new LogWindow(null, sample, german, dark);
        }
        else
        {
            MainWindow main = new MainWindow();
            main.ApplyScreenshotState(dark, german, tab);
            window = main;
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowInTaskbar = false;
        window.Left = -20000;
        window.Top = -20000;
        window.ContentRendered += (sender, e) =>
        {
            try
            {
                SavePng(window, path);
            }
            finally
            {
                window.Close();
                Shutdown(0);
            }
        };
        window.Show();
    }

    // Rasterises the window's content (not its OS chrome) to a PNG at 96 DPI, sized to the
    // laid-out UI.
    private static void SavePng(Window window, string path)
    {
        window.UpdateLayout();
        FrameworkElement content = (FrameworkElement)window.Content;
        int width = (int)Math.Ceiling(content.ActualWidth);
        int height = (int)Math.Ceiling(content.ActualHeight);
        RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        PngBitmapEncoder encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }

    private static string GetArgValue(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static int TryParseTab(string[] args)
    {
        return int.TryParse(GetArgValue(args, "--tab"), out int tab) ? tab : -1;
    }
}
