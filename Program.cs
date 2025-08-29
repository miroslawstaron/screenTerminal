using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace TerminalSelfWriter
{
    /// <summary>
    /// Main entry point and screensaver logic.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
    /// <summary>
    /// Application entry point. Handles command-line arguments for screensaver, preview, and configuration.
    /// </summary>
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // If no arguments, run screensaver
            if (args.Length == 0)
            {
                RunScreensaver();
                return;
            }

            string arg0 = args[0].Trim().ToLowerInvariant();
            // If /s or -s, run screensaver
            if (arg0 == "/s" || arg0 == "-s")
            {
                RunScreensaver();
            }
            else if (arg0.StartsWith("/p") || arg0.StartsWith("-p"))
            {
                IntPtr previewHwnd = IntPtr.Zero;
                // If argument contains ':', try to parse preview HWND
                if (arg0.Contains(":"))
                {
                    var parts = arg0.Split(':');
                    if (parts.Length == 2 && long.TryParse(parts[1], out long h))
                        previewHwnd = new IntPtr(h);
                }
                // If second argument is a valid HWND, use it for preview
                else if (args.Length > 1 && long.TryParse(args[1], out long h))
                {
                    previewHwnd = new IntPtr(h);
                }

                // If a valid preview HWND was found, run in preview mode
                if (previewHwnd != IntPtr.Zero)
                    Application.Run(new PreviewContext(previewHwnd));
            }
            else if (arg0.StartsWith("/c") || arg0.StartsWith("-c"))
            {
                // Support "/c", "/c <HWND>", and "/c:<HWND>" so the Settings button works in Screen Saver Settings
                IntPtr owner = IntPtr.Zero;
                // If argument contains ':', try to parse owner HWND for config dialog
                if (arg0.Contains(":"))
                {
                    var parts = arg0.Split(':');
                    if (parts.Length == 2 && long.TryParse(parts[1], out long h)) owner = new IntPtr(h);
                }
                // If second argument is a valid HWND, use it for config dialog
                else if (args.Length > 1 && long.TryParse(args[1], out long h))
                {
                    owner = new IntPtr(h);
                }

                IWin32Window? parent = owner != IntPtr.Zero ? new HwndWrapper(owner) : null;
                // If no parent HWND, show config dialog without parent
                if (parent is null)
                {
                    using (var config = new ConfigForm(parent))
                    {
                        // If user clicks OK, save config options
                        if (config.ShowDialog(parent) == DialogResult.OK)
                        {
                            TerminalForm.CustomMessage = config.MessageText;
                            TerminalForm.CustomFontSize = config.FontSize;
                        }
                    }
                }
                else
                {
                    using (var config = new ConfigForm(parent))
                    {
                        // If user clicks OK, save config options
                        if (config.ShowDialog(parent) == DialogResult.OK)
                        {
                            TerminalForm.CustomMessage = config.MessageText;
                            TerminalForm.CustomFontSize = config.FontSize;
                        }
                    }
                }
            }
            else
            {
                RunScreensaver();
            }
        }

        private static void RunScreensaver()
    /// <summary>
    /// Launches the screensaver on all screens.
    /// </summary>
        {
            var forms = new Form[Screen.AllScreens.Length];
            // For each screen, create a TerminalForm
            for (int i = 0; i < Screen.AllScreens.Length; i++)
            {
                var scr = Screen.AllScreens[i];
                forms[i] = new TerminalForm(scr.Bounds, previewMode: false, IntPtr.Zero);
            }
            Application.Run(new MultiFormContext(forms));
        }
    }

    internal sealed class MultiFormContext : ApplicationContext
    /// <summary>
    /// Manages multiple forms for multi-monitor screensaver mode.
    /// </summary>
    {
        private int _openForms;
        public MultiFormContext(params Form[] forms)
    /// <summary>
    /// Initializes context and tracks open forms.
    /// </summary>
        {
            _openForms = forms.Length;
            // Show each form and track when closed
            foreach (var f in forms)
            {
                f.FormClosed += (_, __) => { if (Interlocked.Decrement(ref _openForms) == 0) ExitThread(); };
                f.Show();
            }
        }
    }

    internal sealed class PreviewContext : ApplicationContext
    /// <summary>
    /// Handles preview mode for screensaver settings dialog.
    /// </summary>
    {
        public PreviewContext(IntPtr previewHwnd)
    /// <summary>
    /// Initializes preview form embedded in settings dialog.
    /// </summary>
        {
            var f = new TerminalForm(Rectangle.Empty, previewMode: true, previewParent: previewHwnd);
            // Exit thread when preview form is closed
            f.FormClosed += (_, __) => ExitThread();
            f.Show();
        }
    }

    internal sealed class HwndWrapper : IWin32Window
    /// <summary>
    /// Simple wrapper for HWND to use as IWin32Window.
    /// </summary>
    {
        public IntPtr Handle { get; }
        public HwndWrapper(IntPtr h) { Handle = h; }
    /// <summary>
    /// Constructor for HWND wrapper.
    /// </summary>
    }

    internal enum Phase { Typing, Message }
    /// <summary>
    /// Screensaver phase: Typing source or showing message.
    /// </summary>

    internal sealed class ConfigForm : Form
    /// <summary>
    /// Configuration dialog for end message and font size.
    /// </summary>
{
    private readonly TextBox _textBox;
    private readonly NumericUpDown _fontSizeBox;
    private readonly Button _okButton;
    public string MessageText => _textBox.Text;
    public float FontSize => (float)_fontSizeBox.Value;

    public ConfigForm(IWin32Window? owner = null)
    {
        Text = "Configure Terminal Options";
        Size = new Size(400, 220);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        var labelMsg = new Label { Text = "End message:", Location = new Point(16, 16), AutoSize = true };
        _textBox = new TextBox { Location = new Point(16, 40), Width = 350, Text = TerminalForm.CustomMessage ?? "I'm a software and I build myself" };

        var labelFont = new Label { Text = "Font size:", Location = new Point(16, 80), AutoSize = true };
    // Use previous font size if set, otherwise default to 32
        _fontSizeBox = new NumericUpDown { Location = new Point(100, 78), Width = 80, Minimum = 8, Maximum = 72, Value = TerminalForm.CustomFontSize > 0 ? (decimal)TerminalForm.CustomFontSize : 32 };

        _okButton = new Button { Text = "OK", Location = new Point(290, 130), DialogResult = DialogResult.OK };
        AcceptButton = _okButton;

        Controls.Add(labelMsg);
        Controls.Add(_textBox);
        Controls.Add(labelFont);
        Controls.Add(_fontSizeBox);
        Controls.Add(_okButton);
    }
}
    internal sealed class TerminalForm : Form
    /// <summary>
    /// Main screensaver window. Handles drawing, animation, and input.
    /// </summary>
    {
        public static string? CustomMessage = null;
        // P/Invoke for preview embedding & style
        [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
        [DllImport("user32.dll")] private static extern int GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        private const int GWL_STYLE = -16;
        private const int WS_CHILD = 0x40000000;

        private readonly WinFormsTimer _timer = new WinFormsTimer();
        private readonly Stopwatch _sw = new Stopwatch();
        private readonly bool _preview;
        private readonly IntPtr _previewParent;

        public static float CustomFontSize = 32f;

        private Phase _phase = Phase.Typing;
        private string _source = string.Empty;
        private int _srcIndex = 0;
        private double _typeAccum = 0.0;
        private double _messageTime = 0.0;
        private int _paletteIndex = 0;

        private Point _lastMouse;
        private bool _firstMove = true;

        public TerminalForm(Rectangle bounds, bool previewMode, IntPtr previewParent)
    /// <summary>
    /// Initializes the terminal form for a screen or preview.
    /// </summary>
        {
            _preview = previewMode;
            _previewParent = previewParent;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            DoubleBuffered = true;
            ShowInTaskbar = false;
            TopMost = !_preview;

            // Set bounds if not in preview mode
            if (!_preview) Bounds = bounds;

            _source = LoadSelfSource();

            _timer.Interval = 16; // ~60 FPS
            _timer.Tick += OnTick;

            KeyDown += (_, __) => CloseIfNotPreview();
            MouseDown += (_, __) => CloseIfNotPreview();
            MouseMove += OnMouseMoveExit;
        }

        protected override void OnHandleCreated(EventArgs e)
    /// <summary>
    /// Handles embedding in preview parent window.
    /// </summary>
        {
            base.OnHandleCreated(e);
            // If in preview mode and parent HWND is valid, embed form
            if (_preview && _previewParent != IntPtr.Zero)
            {
                SetParent(Handle, _previewParent);
                int style = GetWindowLong(Handle, GWL_STYLE);
                SetWindowLong(Handle, GWL_STYLE, style | WS_CHILD);
                if (GetClientRect(_previewParent, out RECT r) != 0)
                {
                    Size = new Size(r.Right - r.Left, r.Bottom - r.Top);
                    Location = new Point(0, 0);
                }
            }
        }

        protected override void OnShown(EventArgs e)
    /// <summary>
    /// Starts animation and hides cursor.
    /// </summary>
        {
            base.OnShown(e);
            // Hide cursor unless in preview mode
            if (!_preview) Cursor.Hide();
            ResetCycle();
            _sw.Restart();
            _timer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
    /// <summary>
    /// Stops animation and restores cursor.
    /// </summary>
        {
            _timer.Stop();
            _sw.Stop();
            // Restore cursor unless in preview mode
            if (!_preview) Cursor.Show();
            base.OnFormClosed(e);
        }

        private string Prompt => "C:>"; // classic DOS‑style prompt

        private void ResetCycle()
    /// <summary>
    /// Resets animation state for a new cycle.
    /// </summary>
        {
            _phase = Phase.Typing;
            _srcIndex = 0;
            _typeAccum = 0.0;
            _messageTime = 0.0;
        }

        private void OnTick(object? sender, EventArgs e)
    /// <summary>
    /// Animation timer tick: advances typing and message phases.
    /// </summary>
        {
            double dt = _sw.Elapsed.TotalSeconds;
            _sw.Restart();

            // If in typing phase, animate typing effect
            if (_phase == Phase.Typing)
            {
                // Typing speed: random chars/sec in interval (slower in preview)
                var rnd = new Random(Guid.NewGuid().GetHashCode());
                double minCps = _preview ? 60.0 : 120.0;
                double maxCps = _preview ? 120.0 : 200.0;
                double cps = rnd.NextDouble() * (maxCps - minCps) + minCps;
                _typeAccum += dt;
                double charInterval = 1.0 / cps;
                while (_typeAccum >= charInterval && _srcIndex < _source.Length)
                {
                    _srcIndex++;
                    _typeAccum -= charInterval;
                }
                // If all source has been typed, switch to message phase
                if (_srcIndex >= _source.Length)
                {
                    _phase = Phase.Message;
                    _messageTime = 0.0;
                }
            }
            // If in message phase, show message for a while then restart
            else if (_phase == Phase.Message)
            {
                _messageTime += dt;
                // If message has been shown for 10 seconds, cycle palette and restart
                if (_messageTime >= 10.0) // show for 10 seconds, then restart with next palette
                {
                    _paletteIndex = (_paletteIndex + 1) % 4;
                    ResetCycle();
                }
            }

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
    /// <summary>
    /// Draws the terminal window, including scrolling text and end message.
    /// </summary>
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(Color.Black);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Low;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;

            // Palette cycling: green → sepia → gray → red
            Color textColor = _paletteIndex switch
            {
                0 => Color.FromArgb(0, 255, 128), // green
                1 => Color.FromArgb(193, 154, 107), // sepia
                2 => Color.Gainsboro, // gray
                _ => Color.FromArgb(255, 64, 64), // red
            };

            // Terminal font
            float baseSize = _preview ? 8f : 18f;

            float size = CustomFontSize;
            
            using var termFont = new Font("Consolas", baseSize, FontStyle.Regular, GraphicsUnit.Point);

            // If in typing phase, draw scrolling source code
            if (_phase == Phase.Typing)
            {
                string typed = _source.Substring(0, Math.Min(_srcIndex, _source.Length));
                string text = Prompt + typed;

                // Split text into lines and wrap long lines
                int lineHeight = termFont.Height;
                int maxLines = Math.Max(1, (ClientSize.Height - 10) / Math.Max(1, lineHeight));
                int charW = Math.Max(1, TextRenderer.MeasureText("W", termFont, Size.Empty, TextFormatFlags.NoPadding).Width);
                int charsPerLine = Math.Max(10, (ClientSize.Width - 20) / charW);
                var lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                var wrappedLines = new System.Collections.Generic.List<string>();
                foreach (var line in lines)
                {
                    // If line fits, add as is
                    if (line.Length <= charsPerLine)
                        wrappedLines.Add(line);
                    else
                    {
                        int idx = 0;
                        while (idx < line.Length)
                        {
                            int len = Math.Min(charsPerLine, line.Length - idx);
                            wrappedLines.Add(line.Substring(idx, len));
                            idx += len;
                        }
                    }
                }
                // Only show the last maxLines
                // If too many lines, keep only the last visible ones
                if (wrappedLines.Count > maxLines)
                    wrappedLines = wrappedLines.GetRange(wrappedLines.Count - maxLines, maxLines);
                string visibleText = string.Join("\n", wrappedLines);

                var rect = new Rectangle(10, 10, Math.Max(1, ClientSize.Width - 20), Math.Max(1, ClientSize.Height - 20));
                TextRenderer.DrawText(g, visibleText, termFont, rect, textColor,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
            }
            // If in message phase, draw the end message
            else // Message phase
            {
                string message = CustomMessage ?? "I'm a software and I build myself";
                using var bigFont = new Font("Consolas", size, FontStyle.Bold, GraphicsUnit.Point);
                var rect = new Rectangle(20, 20, Math.Max(1, ClientSize.Width - 40), Math.Max(1, ClientSize.Height - 40));
                TextRenderer.DrawText(g, message, bigFont, rect, textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }

        private void OnMouseMoveExit(object? sender, MouseEventArgs e)
    /// <summary>
    /// Closes the screensaver if mouse is moved (exit on user activity).
    /// </summary>
        {
            // Ignore mouse movement in preview mode
            if (_preview) return;
            // Ignore the very first mouse move event
            if (_firstMove)
            {
                _firstMove = false;
                _lastMouse = e.Location;
                return;
            }
            var dx = e.X - _lastMouse.X;
            var dy = e.Y - _lastMouse.Y;
            // If mouse moved enough, close screensaver
            if (dx * dx + dy * dy > 4) Close();
        }

        private void CloseIfNotPreview()
    /// <summary>
    /// Closes the form unless in preview mode.
    /// </summary>
        {
            // Close form unless in preview mode
            if (!_preview) Close();
        }

        private static string LoadSelfSource()
    /// <summary>
    /// Loads the embedded source code for display in the terminal.
    /// </summary>
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                // Prefer the explicit logical name; fall back to anything ending with Program.cs
                var name = asm.GetManifestResourceNames()
                              .FirstOrDefault(n => n.EndsWith("SelfSource.cs", StringComparison.OrdinalIgnoreCase))
                           ?? asm.GetManifestResourceNames()
                              .FirstOrDefault(n => n.EndsWith("Program.cs", StringComparison.OrdinalIgnoreCase));
                // If no embedded source found, return error message
                if (name == null) return "// Unable to locate embedded source.\n";
                using var s = asm.GetManifestResourceStream(name)!;
                using var r = new System.IO.StreamReader(s);
                return r.ReadToEnd();
            }
            catch (Exception ex)
            {
                return "// Error loading source: " + ex.Message + "\n";
            }
        }
    }
}