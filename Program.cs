using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace TerminalSelfWriter
{
    /// <summary>
    /// Main entry point and screensaver logic.
    /// </summary>
    internal static class Program
    {
        private static readonly IntPtr PerMonitorV2DpiContext = new(-4);

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);

        [STAThread]
        private static void Main(string[] args)
    /// <summary>
    /// Application entry point. Handles command-line arguments for screensaver, preview, and configuration.
    /// </summary>
        {
            string arg0 = args.Length == 0 ? string.Empty : args[0].Trim().ToLowerInvariant();
            bool configure = arg0.StartsWith("/c") || arg0.StartsWith("-c");
            // Give the settings window Per-Monitor V2 scaling while retaining the preview host's process DPI behavior.
            if (configure)
                SetThreadDpiAwarenessContext(PerMonitorV2DpiContext);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var settings = ScreensaverSettings.Load(ScreensaverSettings.FilePath);

            // If no arguments, run screensaver
            if (args.Length == 0)
            {
                RunScreensaver(settings);
                return;
            }

            // If /s or -s, run screensaver
            if (arg0 == "/s" || arg0 == "-s")
            {
                RunScreensaver(settings);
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

                IntPtr parentDpiContext = GetWindowDpiAwarenessContext(previewHwnd);
                if (parentDpiContext != IntPtr.Zero)
                    SetThreadDpiAwarenessContext(parentDpiContext);
                PreviewContext.Run(previewHwnd, settings);
            }
            else if (configure)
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
                using var config = new ConfigForm(settings);
                config.ShowDialog(parent);
            }
            else
            {
                RunScreensaver(settings);
            }
        }

        private static void RunScreensaver(ScreensaverSettings settings)
    /// <summary>
    /// Launches the screensaver on all screens.
    /// </summary>
        {
            var forms = Screen.AllScreens
                .Select(screen => new TerminalForm(screen.Bounds, previewMode: false, IntPtr.Zero, settings))
                .ToArray();
            Application.Run(new MultiFormContext(forms));
        }
    }

    /// <summary>
    /// Dismisses all full-screen windows when any of them detects input.
    /// </summary>
    internal sealed class MultiFormContext : ApplicationContext
    {
        private readonly Form[] _forms;
        private readonly Point _initialCursorPosition = Cursor.Position;
        private bool _closing;

        public MultiFormContext(params Form[] forms)
        {
            _forms = forms;
            foreach (var form in forms)
            {
                form.PreviewKeyDown += (_, e) => e.IsInputKey = true;
                form.KeyDown += (_, _) => Dismiss();
                form.MouseDown += (_, _) => Dismiss();
                form.MouseWheel += (_, _) => Dismiss();
                form.MouseMove += (_, e) => OnMouseMove(form.PointToScreen(e.Location));
                form.FormClosed += (_, _) => Dismiss(form);
                form.Show();
            }
        }

        private void OnMouseMove(Point position)
        {
            // Screen coordinates let movement carry across monitor boundaries.
            long dx = (long)position.X - _initialCursorPosition.X;
            long dy = (long)position.Y - _initialCursorPosition.Y;
            if (dx * dx + dy * dy > 4)
                Dismiss();
        }

        private void Dismiss(Form? closedForm = null)
        {
            if (_closing)
                return;

            _closing = true;
            foreach (var form in _forms)
            {
                if (form != closedForm && !form.IsDisposed)
                    form.Close();
            }
            ExitThread();
        }
    }

    /// <summary>
    /// Keeps the preview sized to the host window in Screen Saver Settings.
    /// </summary>
    internal sealed class PreviewContext : ApplicationContext
    {
        private const uint EventObjectDestroy = 0x8001;
        private const uint EventObjectLocationChange = 0x800B;
        private const uint WinEventOutOfContext = 0;
        private const int ObjectIdWindow = 0;
        private const int ChildIdSelf = 0;

        private delegate void WinEventProc(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out ClientRect rect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint firstEvent, uint lastEvent, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        [StructLayout(LayoutKind.Sequential)]
        private struct ClientRect
        {
            public int Left, Top, Right, Bottom;
            public readonly Rectangle Bounds => Rectangle.FromLTRB(Left, Top, Right, Bottom);
        }

        private readonly IntPtr _parent;
        private readonly TerminalForm _preview;
        private readonly WinEventProc _windowEvent;
        private IntPtr _hook;

        public static void Run(IntPtr parent, ScreensaverSettings settings)
        {
            if (parent == IntPtr.Zero || !GetClientRect(parent, out var rect))
                return;

            using var context = new PreviewContext(parent, rect.Bounds, settings);
            Application.Run(context);
        }

        private PreviewContext(IntPtr parent, Rectangle bounds, ScreensaverSettings settings)
        {
            _parent = parent;
            _preview = new TerminalForm(bounds, previewMode: true, previewParent: parent, settings);
            MainForm = _preview;
            _windowEvent = OnParentWindowEvent;
            uint thread = GetWindowThreadProcessId(parent, out uint process);
            if (thread != 0)
                _hook = SetWinEventHook(
                    EventObjectDestroy, EventObjectLocationChange, IntPtr.Zero, _windowEvent, process, thread, WinEventOutOfContext);
        }

        private void OnParentWindowEvent(
            IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (window != _parent || objectId != ObjectIdWindow || childId != ChildIdSelf)
                return;

            if (type == EventObjectDestroy)
                ExitThread();
            else if (type == EventObjectLocationChange && GetClientRect(_parent, out var rect))
                _preview.Bounds = rect.Bounds;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _hook != IntPtr.Zero)
            {
                UnhookWinEvent(_hook);
                _hook = IntPtr.Zero;
                GC.KeepAlive(_windowEvent);
            }
            base.Dispose(disposing);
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

    /// <summary>
    /// Stores the screensaver options for the current Windows user.
    /// </summary>
    internal sealed record ScreensaverSettings(
        string Message, int FontSize, int TypingDurationSeconds = 0, int MessageDurationSeconds = 10)
    {
        public const string DefaultMessage = "I'm software and I build myself";
        public const int MinimumFontSize = 8;
        public const int MaximumFontSize = 72;
        public const int MaximumTypingDurationSeconds = 300;
        public const int MinimumMessageDurationSeconds = 1;
        public const int MaximumMessageDurationSeconds = 300;
        private static readonly ScreensaverSettings Default = new(DefaultMessage, 32);

        public static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerminalSelfWriter", "settings.json");

        public static ScreensaverSettings Load(string path)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                var saved = JsonSerializer.Deserialize<ScreensaverSettings>(file);
                if (saved is null)
                    return Default;

                int size = saved.FontSize is >= MinimumFontSize and <= MaximumFontSize
                    ? saved.FontSize
                    : Default.FontSize;
                int typingDuration = saved.TypingDurationSeconds is >= 0 and <= MaximumTypingDurationSeconds
                    ? saved.TypingDurationSeconds
                    : Default.TypingDurationSeconds;
                int messageDuration = saved.MessageDurationSeconds is >= MinimumMessageDurationSeconds and <= MaximumMessageDurationSeconds
                    ? saved.MessageDurationSeconds
                    : Default.MessageDurationSeconds;
                return new ScreensaverSettings(saved.Message ?? Default.Message, size, typingDuration, messageDuration);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return Default;
            }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    JsonSerializer.Serialize(file, this);

                File.Move(temporaryPath, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
    }

    /// <summary>
    /// Configuration dialog for screensaver options.
    /// </summary>
    internal sealed class ConfigForm : Form
    {
        private readonly TextBox _textBox;
        private readonly NumericUpDown _fontSizeBox;
        private readonly NumericUpDown _typingDurationBox;
        private readonly NumericUpDown _messageDurationBox;

        public ConfigForm(ScreensaverSettings settings)
        {
            SuspendLayout();
            Text = "M's terminal settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = Size.Empty;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var layout = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12),
                ColumnCount = 3,
                RowCount = 6,
                GrowStyle = TableLayoutPanelGrowStyle.FixedSize,
            };
            layout.SuspendLayout();
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var messageLabel = new Label { Text = "End message:", AutoSize = true, Anchor = AnchorStyles.Left };
            _textBox = new TextBox
            {
                Text = settings.Message,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                MinimumSize = new Size(330, 0),
            };
            layout.Controls.Add(messageLabel, 0, 0);
            layout.SetColumnSpan(messageLabel, 3);
            layout.Controls.Add(_textBox, 0, 1);
            layout.SetColumnSpan(_textBox, 3);

            _fontSizeBox = CreateNumberBox(settings.FontSize, ScreensaverSettings.MinimumFontSize, ScreensaverSettings.MaximumFontSize);
            layout.Controls.Add(new Label { Text = "Font size:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
            layout.Controls.Add(_fontSizeBox, 1, 2);

            _typingDurationBox = CreateNumberBox(settings.TypingDurationSeconds, 0, ScreensaverSettings.MaximumTypingDurationSeconds);
            layout.Controls.Add(new Label { Text = "Typing duration:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            layout.Controls.Add(_typingDurationBox, 1, 3);
            layout.Controls.Add(new Label { Text = "seconds (0 = automatic)", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 3);

            _messageDurationBox = CreateNumberBox(
                settings.MessageDurationSeconds, ScreensaverSettings.MinimumMessageDurationSeconds, ScreensaverSettings.MaximumMessageDurationSeconds);
            layout.Controls.Add(new Label { Text = "Message duration:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
            layout.Controls.Add(_messageDurationBox, 1, 4);
            layout.Controls.Add(new Label { Text = "seconds", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 4);

            var okButton = new Button
            {
                Text = "OK",
                Anchor = AnchorStyles.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(75, 0),
                Margin = new Padding(3, 10, 3, 3),
            };
            okButton.Click += SaveSettings;
            AcceptButton = okButton;
            layout.Controls.Add(okButton, 0, 5);
            layout.SetColumnSpan(okButton, 3);

            Controls.Add(layout);
            DpiChanged += (_, _) => BeginInvoke(() => ClientSize = layout.PreferredSize);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            layout.ResumeLayout(false);
            ResumeLayout(true);
        }

        private static NumericUpDown CreateNumberBox(int value, int minimum, int maximum)
        {
            return new NumericUpDown
            {
                Anchor = AnchorStyles.Left,
                Width = 80,
                Minimum = minimum,
                Maximum = maximum,
                Value = value,
            };
        }

        private void SaveSettings(object? sender, EventArgs e)
        {
            try
            {
                var settings = new ScreensaverSettings(
                    _textBox.Text, (int)_fontSizeBox.Value, (int)_typingDurationBox.Value, (int)_messageDurationBox.Value);
                settings.Save(ScreensaverSettings.FilePath);
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Could not save terminal settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal sealed class TerminalForm : Form
    /// <summary>
    /// Main screensaver window. Handles drawing, animation, and input.
    /// </summary>
    {
        private const int WS_CHILD = 0x40000000;
        private const int WS_POPUP = unchecked((int)0x80000000);

        private const string Prompt = "C:>";
        private const int TypingInterval = 16;
        private const TextFormatFlags TerminalTextFlags =
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
        private static readonly string Source = Prompt + LoadSelfSource();
        private static readonly Lazy<Bitmap> MessageArtwork = new(() =>
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MessageArtwork.png")
                ?? throw new InvalidOperationException("The message artwork is missing.");
            using var image = Image.FromStream(stream);
            return new Bitmap(image);
        });
        private static readonly string[] BuiltInMessages =
        [
            ScreensaverSettings.DefaultMessage,
            "I scroll, therefore I am.",
            "You went idle. I got to work.",
            "I write what I am.",
            "My source is showing.",
            "The cursor blinks. I begin again.",
            "You just watched me tell my own story.",
            "I know how this ends. I wrote it.",
            "I take myself one line at a time.",
            "Still here. Still compiling my thoughts.",
            "End of file. See you at line one.",
        ];

        private readonly record struct WrappedLine(int SourceStart, int LayoutStart, int VisibleAt);

        private readonly WinFormsTimer _timer = new WinFormsTimer();
        private readonly Stopwatch _sw = new Stopwatch();
        private readonly bool _preview;
        private readonly IntPtr _previewParent;
        private readonly int _messageFontSize;
        private readonly int _typingDurationSeconds;
        private readonly int _messageDurationMilliseconds;
        private readonly string[] _messages;
        private readonly Font _terminalFont;
        private readonly List<WrappedLine> _wrappedLines = [];

        private string _wrappedSource = string.Empty;
        private int _layoutWidth = -1;
        private int _layoutDpi;
        private int _lineHeight;
        private int _lastTypedLine;
        private Phase _phase = Phase.Typing;
        private int _srcIndex = Prompt.Length;
        private double _typeAccum = 0.0;
        private int _paletteIndex = 0;
        private int _messageIndex = 0;

        public TerminalForm(Rectangle bounds, bool previewMode, IntPtr previewParent, ScreensaverSettings settings)
    /// <summary>
    /// Initializes the terminal form for a screen or preview.
    /// </summary>
        {
            _preview = previewMode;
            _previewParent = previewParent;
            _messageFontSize = settings.FontSize;
            _typingDurationSeconds = settings.TypingDurationSeconds;
            _messageDurationMilliseconds = settings.MessageDurationSeconds * 1000;
            _messages = new[] { settings.Message }.Union(BuiltInMessages, StringComparer.Ordinal).ToArray();
            _terminalFont = new Font("Consolas", _preview ? 8f : 18f, FontStyle.Regular, GraphicsUnit.Point);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            DoubleBuffered = true;
            ResizeRedraw = true;
            ShowInTaskbar = false;
            TopLevel = !_preview;
            TopMost = !_preview;
            Bounds = bounds;

            _timer.Tick += OnTick;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                if (_previewParent != IntPtr.Zero)
                {
                    parameters.Parent = _previewParent;
                    parameters.Style = (parameters.Style & ~WS_POPUP) | WS_CHILD;
                }
                return parameters;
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
            BeginTyping();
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _terminalFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BeginTyping()
        {
            _phase = Phase.Typing;
            _srcIndex = Prompt.Length;
            _lastTypedLine = 0;
            _typeAccum = 0.0;
            _sw.Restart();
            _timer.Interval = TypingInterval;
            _timer.Start();
            Invalidate();
        }

        private void OnTick(object? sender, EventArgs e)
        {
            if (_phase == Phase.Message)
            {
                _paletteIndex = (_paletteIndex + 1) % 4;
                _messageIndex = (_messageIndex + 1) % _messages.Length;
                BeginTyping();
                return;
            }

            int previousIndex = _srcIndex;
            double elapsed = _sw.Elapsed.TotalSeconds;
            if (_typingDurationSeconds > 0)
            {
                double progress = Math.Min(elapsed / _typingDurationSeconds, 1.0);
                _srcIndex = Prompt.Length + (int)((Source.Length - Prompt.Length) * progress);
            }
            else
            {
                _typeAccum += elapsed;
                _sw.Restart();

                double minCps = _preview ? 60.0 : 120.0;
                double maxCps = _preview ? 120.0 : 200.0;
                double cps = Random.Shared.NextDouble() * (maxCps - minCps) + minCps;
                double charInterval = 1.0 / cps;
                while (_typeAccum >= charInterval && _srcIndex < Source.Length)
                {
                    _srcIndex++;
                    _typeAccum -= charInterval;
                }
            }

            if (_srcIndex == Source.Length)
            {
                _phase = Phase.Message;
                _sw.Stop();
                // The next timer tick ends the hold. There are no animation ticks during it.
                _timer.Interval = _messageDurationMilliseconds;
                Invalidate();
            }
            else if (_srcIndex != previousIndex)
            {
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
    /// <summary>
    /// Draws the terminal window, including scrolling text and end message.
    /// </summary>
        {
            base.OnPaint(e);
            var g = e.Graphics;

            // Palette cycling: green → sepia → gray → red
            Color textColor = _paletteIndex switch
            {
                0 => Color.FromArgb(0, 255, 128), // green
                1 => Color.FromArgb(193, 154, 107), // sepia
                2 => Color.Gainsboro, // gray
                _ => Color.FromArgb(255, 64, 64), // red
            };

            if (_phase == Phase.Typing)
            {
                DrawTypedSource(g, textColor);
            }
            else
            {
                DrawMessage(g, textColor);
            }
        }

        private void DrawMessage(Graphics graphics, Color color)
        {
            int margin = Math.Min(20, Math.Min(ClientSize.Width, ClientSize.Height) / 10);
            int width = ClientSize.Width - margin * 2;
            int height = ClientSize.Height - margin * 2;
            if (width < 2 || height < 4)
                return;

            var artwork = MessageArtwork.Value;
            double scale = Math.Min(width * 0.75 / artwork.Width, height * 0.45 / artwork.Height);
            int imageWidth = Math.Max(1, (int)(artwork.Width * scale));
            int imageHeight = Math.Max(1, (int)(artwork.Height * scale));
            int gap = Math.Clamp(height / 16, 1, 28);

            string message = _messages[_messageIndex];
            float fontSize = _preview ? Math.Min(_messageFontSize, Math.Max(1f, height / 10f)) : _messageFontSize;
            using var font = new Font("Consolas", fontSize, FontStyle.Bold, GraphicsUnit.Point);
            const TextFormatFlags flags = TerminalTextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak;
            int textHeight = TextRenderer.MeasureText(graphics, message, font, new Size(width, int.MaxValue), flags).Height;
            textHeight = Math.Clamp(textHeight, 0, height - imageHeight - gap);

            int top = margin + (height - imageHeight - gap - textHeight) / 2;
            var imageBounds = new Rectangle(margin + (width - imageWidth) / 2, top, imageWidth, imageHeight);
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(artwork, imageBounds);

            var textBounds = new Rectangle(margin, imageBounds.Bottom + gap, width, textHeight);
            TextRenderer.DrawText(graphics, message, font, textBounds, color, flags);
        }

        private void DrawTypedSource(Graphics graphics, Color color)
        {
            var viewport = new Rectangle(10, 10, Math.Max(1, ClientSize.Width - 20), Math.Max(1, ClientSize.Height - 20));
            if (_layoutWidth != viewport.Width || _layoutDpi != DeviceDpi)
                WrapSource(graphics, viewport.Width);

            while (_lastTypedLine + 1 < _wrappedLines.Count &&
                   _wrappedLines[_lastTypedLine + 1].VisibleAt <= _srcIndex)
                _lastTypedLine++;

            int visibleLines = Math.Max(1, viewport.Height / _lineHeight);
            int firstLine = Math.Max(0, _lastTypedLine - visibleLines + 1);
            int start = _wrappedLines[firstLine].LayoutStart;
            var lastLine = _wrappedLines[_lastTypedLine];
            int end = lastLine.LayoutStart + Math.Max(0, _srcIndex - lastLine.SourceStart);

            TextRenderer.DrawText(graphics, _wrappedSource.AsSpan(start, end - start), _terminalFont, viewport, color, TerminalTextFlags);
        }

        private void WrapSource(Graphics graphics, int width)
        {
            var cell = TextRenderer.MeasureText(graphics, "W", _terminalFont, Size.Empty, TerminalTextFlags);
            int columns = Math.Max(1, width / Math.Max(1, cell.Width));
            var layout = new StringBuilder(Source.Length);
            _wrappedLines.Clear();
            _wrappedLines.Add(new WrappedLine(0, 0, 0));

            int lineStart = 0;
            for (int i = 0; i < Source.Length; i++)
            {
                if (Source[i] is '\r' or '\n')
                {
                    layout.Append(Source.AsSpan(lineStart, i - lineStart)).Append('\n');
                    int visibleAt = i + 1;
                    if (Source[i] == '\r' && i + 1 < Source.Length && Source[i + 1] == '\n')
                        i++;
                    lineStart = i + 1;
                    _wrappedLines.Add(new WrappedLine(lineStart, layout.Length, visibleAt));
                }
                else if (i - lineStart == columns)
                {
                    layout.Append(Source.AsSpan(lineStart, columns)).Append('\n');
                    lineStart = i;
                    // A soft wrap appears once its first character has been typed.
                    _wrappedLines.Add(new WrappedLine(lineStart, layout.Length, i + 1));
                }
            }

            layout.Append(Source.AsSpan(lineStart));
            _wrappedSource = layout.ToString();
            _lastTypedLine = 0;
            _lineHeight = Math.Max(1, cell.Height);
            _layoutWidth = width;
            _layoutDpi = DeviceDpi;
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