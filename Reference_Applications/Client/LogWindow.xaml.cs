using System.Windows;
using System.Windows.Media;

namespace PLCcom.Mqtt.SampleApplications.Client;

// Detached large log viewer. It mirrors the docked log live (append, trim, clear,
// theme and language changes) and adds an auto-scroll toggle, so an operator can
// either follow the newest lines or hold a scroll position while analysing older
// output. It never keeps its own history: the shown text is always the same
// retained content as the docked log box, so the max-lines cap stays effective.
internal partial class LogWindow : Window
{
    internal LogWindow(Window owner, string initialText, bool german, bool dark)
    {
        Owner = owner;
        InitializeComponent();
        WindowLogBox.Text = initialText;
        ApplyLanguage(german);
        ApplyTheme(dark);
        FollowTail();
    }

    internal void AppendLine(string line)
    {
        // AppendText leaves the scroll position untouched, so with auto-scroll
        // off the view stays exactly where the user scrolled to.
        WindowLogBox.AppendText(line);
        FollowTail();
    }

    // Removes the same number of leading characters the docked log dropped; any
    // inconsistency falls back to rebuilding from the retained docked content.
    internal void RemoveLeadingCharacters(int count, string retainedText)
    {
        double verticalOffset = WindowLogBox.VerticalOffset;
        double horizontalOffset = WindowLogBox.HorizontalOffset;
        string text = WindowLogBox.Text;
        WindowLogBox.Text = count >= 0 && count <= text.Length ? text.Substring(count) : retainedText;
        // Setting Text resets the viewport; restore it so trimming behaves like a
        // document head removal and never jumps while auto-scroll is off.
        WindowLogBox.ScrollToVerticalOffset(verticalOffset);
        WindowLogBox.ScrollToHorizontalOffset(horizontalOffset);
        FollowTail();
    }

    internal void ClearText()
    {
        WindowLogBox.Clear();
    }

    internal void ApplyLanguage(bool german)
    {
        Title = german ? "Logausgabe (Live-Ansicht)" : "Log output (live view)";
        AutoScrollCheck.Content = german ? "Automatisch scrollen" : "Auto-scroll";
    }

    // Same palette values as the main window; the log surface intentionally stays
    // dark-friendly in both themes like the docked log.
    internal void ApplyTheme(bool dark)
    {
        if (dark)
        {
            SetBrush("WindowBrush", "#171D25");
            SetBrush("StrokeBrush", "#3A4452");
            SetBrush("TextBrush", "#E8ECF2");
            SetBrush("LogBrush", "#12181F");
            SetBrush("LogTextBrush", "#E4EEF2");
        }
        else
        {
            SetBrush("WindowBrush", "#EDF1F5");
            SetBrush("StrokeBrush", "#D4DCE4");
            SetBrush("TextBrush", "#1B2733");
            SetBrush("LogBrush", "#FAFBFD");
            SetBrush("LogTextBrush", "#1B2733");
        }
    }

    private void FollowTail()
    {
        if (AutoScrollCheck.IsChecked == true)
        {
            WindowLogBox.ScrollToEnd();
        }
    }

    private void SetBrush(string key, string hex)
    {
        Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }
}
