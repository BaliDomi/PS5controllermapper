// PS5controllermapperdemo – felhasználói felület és koordinációs réteg (szakdolgozat 5.2., 5.3., 6.9–6.11. alfejezet)
//
// A régi prototípus MainWindow-ja DispatcherTimerrel, a UI-szálon olvasta és képezte le az állapotot.
// Az új, szálakat szétválasztó koordinációs réteg, a kiesésdetektálás, a feldolgozási idő mérése és a
// mérési kapcsolók MI segítségével készültek. Jelölés (#region blokkok):
//   [AI2] Anthropic, Claude (Claude Opus 5.5), 2026. 10. 19.

using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PS5controllermapperdemo.Models;
using PS5controllermapperdemo.Services;

namespace PS5controllermapperdemo
{
    public partial class MainWindow : Window
    {
        // --- Komponensek (5.2. alfejezet) ---
        private readonly DualSenseReader _reader = new();
        private readonly MappingService _mapping = new();
        private readonly VirtualPadService _pad = new();
        private readonly HidHideService _hidHide = new();
        private readonly MeasurementLogger _measureLog = new();
        private readonly DispatcherTimer _uiTimer;

        private MappingConfiguration _customConfig = MappingConfiguration.Default;
        private bool _suppressUiEvents;

        #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – szálak közötti megosztott állapot (lock + Interlocked)

        // Zárral védett megosztott állapot (olvasószál ír, UI-szál olvas)
        private readonly object _stateLock = new();
        private DualSenseState _lastPs;
        private XInputReport _lastX;
        private readonly byte[] _rawCopy = new byte[80];
        private int _rawLen;
        private int _rawOffset = 1;
        private bool _hasState;
        private long _procTicksSum;
        private long _procTicksMax;
        private long _procCount;

        // Atomi számlálók
        private long _reportsReceived;
        private long _reportsSent;
        private long _droppedReports;

        // Csak az olvasószál használja
        private int _lastSeq = -1;
        private XInputReport _lastSubmitted;
        private XButtons _lastLoggedXButtons;
        private long _lastAxisSampleTs;

        // UI-szál → olvasószál jelzők
        private volatile bool _sendToPad;
        private volatile bool _forceSubmit;

        // Csak a UI-szál használja (statisztika, kiemelés)
        private readonly byte[] _prevShownRaw = new byte[12];
        private long _prevReceived;
        private long _prevSent;
        private DateTime _lastStatsTime = DateTime.Now;

        #endregion

        // --- Felület elemei, amelyeket kódból hozunk létre ---
        private readonly TextBlock[] _rawCells = new TextBlock[12];
        private static readonly string[] RawLabels = { "ID", "LX", "LY", "RX", "RY", "L2", "R2", "SEQ", "B1", "B2", "B3", "--" };

        private static readonly (string Label, PsButtons Flag)[] PsChipDefs =
        {
            ("Cross", PsButtons.Cross), ("Circle", PsButtons.Circle), ("Square", PsButtons.Square), ("Triangle", PsButtons.Triangle),
            ("L1", PsButtons.L1), ("R1", PsButtons.R1), ("L2", PsButtons.L2Digital), ("R2", PsButtons.R2Digital),
            ("Create", PsButtons.Create), ("Options", PsButtons.Options), ("L3", PsButtons.L3), ("R3", PsButtons.R3),
            ("PS", PsButtons.PS), ("Touchpad", PsButtons.Touchpad), ("Mute", PsButtons.Mute),
            ("D-Up", PsButtons.DPadUp), ("D-Right", PsButtons.DPadRight), ("D-Down", PsButtons.DPadDown), ("D-Left", PsButtons.DPadLeft),
        };

        private static readonly (string Label, XButtons Flag)[] XChipDefs =
        {
            ("A", XButtons.A), ("B", XButtons.B), ("X", XButtons.X), ("Y", XButtons.Y),
            ("LB", XButtons.LB), ("RB", XButtons.RB), ("Back", XButtons.Back), ("Start", XButtons.Start),
            ("LS", XButtons.LeftThumb), ("RS", XButtons.RightThumb), ("Guide", XButtons.Guide),
            ("D-Up", XButtons.DPadUp), ("D-Right", XButtons.DPadRight), ("D-Down", XButtons.DPadDown), ("D-Left", XButtons.DPadLeft),
        };

        private readonly Border[] _psChips = new Border[PsChipDefs.Length];
        private readonly Border[] _xChips = new Border[XChipDefs.Length];

        private static readonly Brush ChipOff = Freeze(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3D)));
        private static readonly Brush ChipPs = Freeze(new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)));
        private static readonly Brush ChipX = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));
        private static readonly Brush DotOn = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));
        private static readonly Brush DotOff = Freeze(new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)));
        private static readonly Brush DotError = Freeze(new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)));
        private static readonly Brush ByteNormal = Brushes.White;
        private static readonly Brush ByteChanged = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));

        public MainWindow()
        {
            InitializeComponent();
            BuildDynamicUi();

            _reader.ReportReceived += OnReport;
            _reader.ConnectionChanged += OnConnectionChanged;
            _reader.StatusMessage += msg => Dispatcher.InvokeAsync(() => AddLog(msg));

            // UI-szál: kb. 30 Hz-es frissítés (5.3. alfejezet)
            _uiTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            ApplyProfileFromUi();
            _reader.Start();
            AddLog("Application started. Reader thread running.");
        }

        // =====================================================================
        //  OLVASÓSZÁL – "forró útvonal": nincs UI-hívás és lemezművelet
        // =====================================================================

        #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – riportfeldolgozás az olvasószálon, feldolgozási idő mérése (6.10.)

        private void OnReport(in DualSenseState s, byte[] raw, int length, int b)
        {
            long t0 = Stopwatch.GetTimestamp();

            #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – sorszám alapú kiesésdetektálás (6.9. alfejezet, a 7.3. hibajavítással)

            int seq = raw[b + 6];

            if (_lastSeq >= 0 && seq != _lastSeq)
            {
                int expected = (_lastSeq + 1) & 0xFF;
                if (seq != expected)
                {
                    int missed = (seq - expected) & 0xFF;
                    Interlocked.Add(ref _droppedReports, missed);
                    _measureLog.EnqueueEvent("Kiesés", "SEQ ugras: " + _lastSeq
                        + " -> " + seq + " (kb. " + missed + " kimaradt riport)");
                }
            }
            _lastSeq = seq;

            #endregion

            // Leképezés
            XInputReport x = _mapping.Map(in s);

            // Virtuális kontroller frissítése – csak ha az állapot ténylegesen megváltozott (6.6.)
            if (_sendToPad && _pad.IsActive)
            {
                if (_forceSubmit || x != _lastSubmitted)
                {
                    _pad.Submit(in x);
                    _lastSubmitted = x;
                    _forceSubmit = false;
                    Interlocked.Increment(ref _reportsSent);
                }
            }

            long elapsed = Stopwatch.GetTimestamp() - t0;
            Interlocked.Increment(ref _reportsReceived);

            // Megosztott állapot frissítése a felület számára
            lock (_stateLock)
            {
                _lastPs = s;
                _lastX = x;
                int n = Math.Min(length, _rawCopy.Length);
                Buffer.BlockCopy(raw, 0, _rawCopy, 0, n);
                _rawLen = n;
                _rawOffset = b;
                _hasState = true;

                _procTicksSum += elapsed;
                if (elapsed > _procTicksMax) _procTicksMax = elapsed;
                _procCount++;
            }

            // Naplózás: csak szövegsor kerül a várakozási sorba (nem blokkoló)
            if (_measureLog.IsRunning)
            {
                if (x.Buttons != _lastLoggedXButtons)
                {
                    _lastLoggedXButtons = x.Buttons;
                    _measureLog.EnqueueEvent("Gomb", "PS=" + s.Buttons + " -> Xbox=" + x.Buttons);
                }

                // Tengelyminták kb. 20 Hz-re ritkítva
                if (_measureLog.AxisLogging)
                {
                    long now = Stopwatch.GetTimestamp();
                    if (now - _lastAxisSampleTs >= Stopwatch.Frequency / 20)
                    {
                        _lastAxisSampleTs = now;
                        _measureLog.EnqueueAxes(s.LX, s.LY, s.RX, s.RY, s.L2, s.R2,
                                                x.ThumbLX, x.ThumbLY, x.ThumbRX, x.ThumbRY, x.LeftTrigger, x.RightTrigger);
                    }
                }
            }
            else
            {
                _lastLoggedXButtons = x.Buttons;
            }
        }

        private void OnConnectionChanged(bool connected, string? type)
        {
            if (connected)
            {
                // Új kapcsolat: az első riport ne okozzon hamis SEQ-ugrást
                _lastSeq = -1;
                _forceSubmit = true;
                _measureLog.EnqueueEvent("Allapot", "DualSense csatlakozva (" + type + ")");
            }
            else
            {
                // Bontáskor semleges állapot a virtuális kontrollernek, hogy ne maradjon "beragadt" gomb
                if (_pad.IsActive)
                {
                    var neutral = default(XInputReport);
                    _pad.Submit(in neutral);
                    _lastSubmitted = neutral;
                }
                _measureLog.EnqueueEvent("Allapot", "DualSense lecsatlakozott");
            }

            Dispatcher.InvokeAsync(() => UpdateStatusIndicators());
        }

        #endregion

        // =====================================================================
        //  UI-SZÁL – kb. 30 Hz megjelenítés, másodpercenként statisztika + Flush
        // =====================================================================

        private void UiTimer_Tick(object? sender, EventArgs e)
        {
            DualSenseState ps;
            XInputReport x;
            bool has;
            int rawLen, b;
            byte[] raw = new byte[_rawCopy.Length];

            lock (_stateLock)
            {
                ps = _lastPs;
                x = _lastX;
                has = _hasState;
                rawLen = _rawLen;
                b = _rawOffset;
                Buffer.BlockCopy(_rawCopy, 0, raw, 0, raw.Length);
            }

            if (has)
            {
                RenderRaw(raw, rawLen, b);
                RenderPs(ps);
                RenderX(x);
            }

            if ((DateTime.Now - _lastStatsTime).TotalMilliseconds >= 1000)
            {
                UpdateStatistics();
            }
        }

        #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – másodpercenkénti statisztika és CSV-flush a UI-szálon

        private void UpdateStatistics()
        {
            DateTime now = DateTime.Now;
            double seconds = (now - _lastStatsTime).TotalSeconds;
            _lastStatsTime = now;

            long received = Interlocked.Read(ref _reportsReceived);
            long sent = Interlocked.Read(ref _reportsSent);
            long dropped = Interlocked.Read(ref _droppedReports);

            long sum, max, count;
            lock (_stateLock)
            {
                sum = _procTicksSum; max = _procTicksMax; count = _procCount;
                _procTicksSum = 0; _procTicksMax = 0; _procCount = 0;
            }

            long recvPerSec = (long)Math.Round((received - _prevReceived) / seconds);
            long sentPerSec = (long)Math.Round((sent - _prevSent) / seconds);
            _prevReceived = received;
            _prevSent = sent;

            double tickToUs = 1_000_000.0 / Stopwatch.Frequency;
            double avgUs = count > 0 ? sum * tickToUs / count : 0;
            double maxUs = max * tickToUs;

            StatsText.Text =
                "Input reports/s   : " + recvPerSec + "\n" +
                "Reports sent/s    : " + sentPerSec + "  (only on change)\n" +
                "Our processing    : avg " + avgUs.ToString("0") + " us, max " + maxUs.ToString("0") + " us\n" +
                "(map + ViGEm submit, per report)\n" +
                "Dropped (SEQ)     : " + dropped + "  (USB only)";

            if (_measureLog.IsRunning)
            {
                _measureLog.EnqueuePerformance(recvPerSec, sentPerSec, avgUs, maxUs, dropped);
                _measureLog.Flush();   // lemezírás kizárólag itt, a UI-szálon
            }
        }

        #endregion

        // ---------------------------------------------------------------------
        //  Megjelenítés
        // ---------------------------------------------------------------------

        private void RenderRaw(byte[] raw, int len, int b)
        {
            for (int i = 0; i < 12; i++)
            {
                int idx = i == 0 ? 0 : b + (i - 1);
                byte v = idx < len ? raw[idx] : (byte)0;
                var cell = _rawCells[i];
                cell.Text = v.ToString("X2");
                cell.Foreground = v != _prevShownRaw[i] ? ByteChanged : ByteNormal;
                _prevShownRaw[i] = v;
            }
        }

        private void RenderPs(in DualSenseState s)
        {
            PlaceDot(PsLeftDot, s.LX / 255.0, s.LY / 255.0);
            PlaceDot(PsRightDot, s.RX / 255.0, s.RY / 255.0);
            PsL2Bar.Value = s.L2; PsL2Text.Text = s.L2.ToString();
            PsR2Bar.Value = s.R2; PsR2Text.Text = s.R2.ToString();
            for (int i = 0; i < PsChipDefs.Length; i++)
                _psChips[i].Background = (s.Buttons & PsChipDefs[i].Flag) != 0 ? ChipPs : ChipOff;
        }

        private void RenderX(in XInputReport x)
        {
            byte[] bytes = x.ToBytes();
            var sb = new StringBuilder();
            sb.AppendLine("type/size  wButtons  LT  RT  LX     LY     RX     RY     padding");
            sb.Append(Hex(bytes, 0, 2)).Append("      ")
              .Append(Hex(bytes, 2, 2)).Append("     ")
              .Append(bytes[4].ToString("X2")).Append("  ")
              .Append(bytes[5].ToString("X2")).Append("  ")
              .Append(Hex(bytes, 6, 2)).Append("  ")
              .Append(Hex(bytes, 8, 2)).Append("  ")
              .Append(Hex(bytes, 10, 2)).Append("  ")
              .Append(Hex(bytes, 12, 2)).Append("  ")
              .Append(Hex(bytes, 14, 6));
            XusbText.Text = sb.ToString();

            XusbDecodedText.Text =
                "wButtons = 0x" + ((ushort)x.Buttons).ToString("X4") + "\n" +
                "LX=" + x.ThumbLX + "  LY=" + x.ThumbLY + "  RX=" + x.ThumbRX + "  RY=" + x.ThumbRY;

            // Megjelenítéshez: XInput Y felfelé pozitív → képernyőn felfelé
            PlaceDot(XLeftDot, (x.ThumbLX + 32768) / 65535.0, 1.0 - (x.ThumbLY + 32768) / 65535.0);
            PlaceDot(XRightDot, (x.ThumbRX + 32768) / 65535.0, 1.0 - (x.ThumbRY + 32768) / 65535.0);
            XLtBar.Value = x.LeftTrigger; XLtText.Text = x.LeftTrigger.ToString();
            XRtBar.Value = x.RightTrigger; XRtText.Text = x.RightTrigger.ToString();
            for (int i = 0; i < XChipDefs.Length; i++)
                _xChips[i].Background = (x.Buttons & XChipDefs[i].Flag) != 0 ? ChipX : ChipOff;
        }

        private static void PlaceDot(Ellipse dot, double nx, double ny)
        {
            const double size = 90, d = 12;
            Canvas.SetLeft(dot, Math.Clamp(nx, 0, 1) * (size - d));
            Canvas.SetTop(dot, Math.Clamp(ny, 0, 1) * (size - d));
        }

        private void UpdateStatusIndicators()
        {
            if (_reader.IsConnected)
            {
                ControllerDot.Fill = DotOn;
                ControllerStatusText.Text = "Controller: DualSense connected (" + _reader.ConnectionType + ")";
            }
            else
            {
                ControllerDot.Fill = DotError;
                ControllerStatusText.Text = "Controller: not connected";
            }

            PadDot.Fill = _pad.IsActive ? DotOn : DotOff;
            PadStatusText.Text = _pad.IsActive ? "Virtual pad: Xbox 360 active" : "Virtual pad: off";

            HideDot.Fill = _hidHide.IsHidden ? DotOn : DotOff;
            HideStatusText.Text = _hidHide.IsHidden ? "HidHide: original hidden" : "HidHide: off";
        }

        // ---------------------------------------------------------------------
        //  Kapcsolók és profilok
        // ---------------------------------------------------------------------

        #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – virtuális kontroller, HidHide és mérés kapcsolói

        private void SendToPadCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            if (SendToPadCheck.IsChecked == true)
            {
                if (_pad.TryStart(out string error))
                {
                    _forceSubmit = true;
                    _sendToPad = true;
                    AddLog("Virtual Xbox 360 pad created (one persistent device).");
                    _measureLog.EnqueueEvent("Allapot", "Virtuális Xbox 360 kontroller bekapcsolva");
                }
                else
                {
                    AddLog(error);
                    SetCheckSilently(SendToPadCheck, false);
                }
            }
            else
            {
                _sendToPad = false;
                _pad.Stop();
                AddLog("Virtual Xbox 360 pad removed.");
                _measureLog.EnqueueEvent("Allapot", "Virtuális Xbox 360 kontroller kikapcsolva");
            }
            UpdateStatusIndicators();
        }

        private void HideCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            if (HideCheck.IsChecked == true)
            {
                string? path = _reader.DevicePath;
                if (!_reader.IsConnected || path == null)
                {
                    AddLog("Connect the DualSense first, then enable hiding.");
                    SetCheckSilently(HideCheck, false);
                    return;
                }

                if (_hidHide.Hide(path, out string msg))
                {
                    AddLog(msg);
                    _measureLog.EnqueueEvent("Allapot", "HidHide elrejtés bekapcsolva");
                    // Az elrejtés megszakíthatja a megnyitott kapcsolatot → olvasó újraindítása
                    _reader.Restart();
                }
                else
                {
                    AddLog(msg);
                    SetCheckSilently(HideCheck, false);
                }
            }
            else
            {
                _hidHide.Unhide(out string msg);
                AddLog(msg);
                _measureLog.EnqueueEvent("Allapot", "HidHide elrejtés kikapcsolva");
            }
            UpdateStatusIndicators();
        }

        private void MeasureCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (MeasureCheck.IsChecked == true)
            {
                try
                {
                    _measureLog.Start(AxisCheck.IsChecked == true);
                    AddLog("Measurement started: " + _measureLog.Folder);
                }
                catch (Exception ex)
                {
                    AddLog("Could not start measurement: " + ex.Message);
                    SetCheckSilently(MeasureCheck, false);
                }
            }
            else
            {
                _measureLog.Stop();
                AddLog("Measurement stopped. Files: " + _measureLog.Folder);
            }
        }

        private void AxisCheck_Changed(object sender, RoutedEventArgs e)
        {
            _measureLog.SetAxisLogging(AxisCheck.IsChecked == true);
        }

        #endregion

        private void ListDevicesButton_Click(object sender, RoutedEventArgs e)
        {
            var list = DualSenseReader.ListSonyDevices();
            AddLog("Sony HID devices: " + list.Count);
            foreach (var line in list)
                AddLog("  " + line);
        }

        private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_rawCells[0] == null) return;   // InitializeComponent közben még nincs kész a felület
            ApplyProfileFromUi();
        }

        private void FaceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if ((MappingProfile)ProfileCombo.SelectedIndex != MappingProfile.Custom) return;

            _customConfig = new MappingConfiguration(
                (XboxFaceButton)CrossCombo.SelectedIndex,
                (XboxFaceButton)CircleCombo.SelectedIndex,
                (XboxFaceButton)SquareCombo.SelectedIndex,
                (XboxFaceButton)TriangleCombo.SelectedIndex);
            ApplyProfileFromUi();
        }

        /// <summary>
        /// Új MappingConfiguration létrehozása és atomi cseréje (a felület szálán).
        /// </summary>
        private void ApplyProfileFromUi()
        {
            if (CrossCombo == null) return;

            var profile = (MappingProfile)Math.Max(0, ProfileCombo.SelectedIndex);
            MappingConfiguration cfg = MappingService.GetConfiguration(profile, _customConfig);
            _mapping.Configuration = cfg;

            _suppressUiEvents = true;
            CrossCombo.SelectedIndex = (int)cfg.CrossTarget;
            CircleCombo.SelectedIndex = (int)cfg.CircleTarget;
            SquareCombo.SelectedIndex = (int)cfg.SquareTarget;
            TriangleCombo.SelectedIndex = (int)cfg.TriangleTarget;
            bool editable = profile == MappingProfile.Custom;
            CrossCombo.IsEnabled = CircleCombo.IsEnabled = SquareCombo.IsEnabled = TriangleCombo.IsEnabled = editable;
            _suppressUiEvents = false;

            ActiveTableText.Text =
                "Cross    -> " + cfg.CrossTarget + "\n" +
                "Circle   -> " + cfg.CircleTarget + "\n" +
                "Square   -> " + cfg.SquareTarget + "\n" +
                "Triangle -> " + cfg.TriangleTarget;

            _measureLog.EnqueueEvent("Allapot", "Profil: " + profile + " (Cross->" + cfg.CrossTarget
                + ", Circle->" + cfg.CircleTarget + ", Square->" + cfg.SquareTarget + ", Triangle->" + cfg.TriangleTarget + ")");
        }

        // ---------------------------------------------------------------------
        //  Biztonságos leállás
        // ---------------------------------------------------------------------

        #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – biztonságos leállás (elrejtés visszavonása, virtuális eszköz megszüntetése)

        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            _uiTimer.Stop();

            if (_hidHide.IsHidden)
                _hidHide.Unhide(out _);          // a fizikai kontroller ne maradjon elrejtve

            _sendToPad = false;
            _pad.Stop();                          // a virtuális eszköz megszűnik
            _reader.Stop();
            _measureLog.Stop();                   // a pufferben maradt sorok kiírása
        }

        #endregion

        // ---------------------------------------------------------------------
        //  Segédfüggvények
        // ---------------------------------------------------------------------

        private void BuildDynamicUi()
        {
            var mono = new FontFamily("Consolas");
            var muted = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
            for (int i = 0; i < 12; i++)
            {
                RawLabelsPanel.Children.Add(new TextBlock { Text = RawLabels[i], Width = 30, FontFamily = mono, Foreground = muted });
                _rawCells[i] = new TextBlock { Text = "--", Width = 30, FontFamily = mono, Foreground = ByteNormal };
                RawBytesPanel.Children.Add(_rawCells[i]);
            }

            for (int i = 0; i < PsChipDefs.Length; i++)
            {
                _psChips[i] = MakeChip(PsChipDefs[i].Label);
                PsButtonsPanel.Children.Add(_psChips[i]);
            }
            for (int i = 0; i < XChipDefs.Length; i++)
            {
                _xChips[i] = MakeChip(XChipDefs[i].Label);
                XButtonsPanel.Children.Add(_xChips[i]);
            }

            foreach (var combo in new[] { CrossCombo, CircleCombo, SquareCombo, TriangleCombo })
            {
                combo.Items.Add("A");
                combo.Items.Add("B");
                combo.Items.Add("X");
                combo.Items.Add("Y");
            }

            UpdateStatusIndicators();
        }

        private static Border MakeChip(string label) => new()
        {
            Background = ChipOff,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Child = new TextBlock { Text = label, Foreground = Brushes.White },
        };

        private void SetCheckSilently(CheckBox box, bool value)
        {
            _suppressUiEvents = true;
            box.IsChecked = value;
            _suppressUiEvents = false;
        }

        private void AddLog(string message)
        {
            LogList.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + message);
            while (LogList.Items.Count > 500)
                LogList.Items.RemoveAt(0);
            LogList.ScrollIntoView(LogList.Items[^1]);
        }


        private static string Hex(byte[] b, int offset, int count)
        {
            var sb = new StringBuilder(count * 3);
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(b[offset + i].ToString("X2"));
            }
            return sb.ToString();
        }

        private static Brush Freeze(SolidColorBrush b)
        {
            b.Freeze();
            return b;
        }
    }
}
