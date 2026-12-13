// PS5controllermapperdemo – a kontroller felismerése, megnyitása, riportok olvasása és értelmezése
// (szakdolgozat 6.3. és 6.4. alfejezet)
//
// A régi prototípus (ControllerService) időzítőről, minden lekérdezésnél újranyitva olvasta az eszközt,
// és nem kezelte a Bluetooth-inicializálást. Ezeket az instabil részeket az MI segítségével írtam át
// dedikált olvasószálra. Az MI-vel készült részek #region blokkokkal vannak jelölve:
//   [AI2] Anthropic, Claude (Claude Opus 5.5), 2026. 10. 19.

using System.IO;
using System.Text;
using HidSharp;
using PS5controllermapperdemo.Models;

namespace PS5controllermapperdemo.Services
{
    /// <summary>Riport-esemény: az olvasószálon hívódik meg.</summary>
    public delegate void DualSenseReportHandler(in DualSenseState state, byte[] raw, int length, int dataOffset);

    public sealed class DualSenseReader : IDisposable
    {
        public const int SonyVendorId = 0x054C;
        public const int DualSenseProductId = 0x0CE6;
        public const int DualSenseEdgeProductId = 0x0DF2;

        /// <summary>Új, értelmezett riport (olvasószálon!).</summary>
        public event DualSenseReportHandler? ReportReceived;

        /// <summary>Kapcsolódás / bontás (olvasószálon!). A második paraméter: "USB" vagy "Bluetooth".</summary>
        public event Action<bool, string?>? ConnectionChanged;

        /// <summary>Állapotüzenet a felület számára (olvasószálon!).</summary>
        public event Action<string>? StatusMessage;

        public bool IsConnected { get; private set; }
        public string? ConnectionType { get; private set; }
        public string? DevicePath { get; private set; }

        #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – dedikált olvasószál, újracsatlakozás, Bluetooth-inicializálás

        private Thread? _thread;
        private volatile bool _stopRequested;
        private HidStream? _stream;
        private readonly object _streamLock = new();

        public void Start()
        {
            if (_thread != null) return;
            _stopRequested = false;
            _thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Name = "DualSenseReader",
                Priority = ThreadPriority.AboveNormal,   // a normálnál magasabb prioritás (5.3.)
            };
            _thread.Start();
        }

        public void Stop()
        {
            _stopRequested = true;
            lock (_streamLock)
            {
                try { _stream?.Dispose(); } catch { /* a blokkoló Read így hamarabb visszatér */ }
            }
            _thread?.Join(1500);
            _thread = null;
        }

        /// <summary>Leállítás és újraindítás (pl. a HidHide-elrejtés után, 6.7.).</summary>
        public void Restart()
        {
            Stop();
            Start();
        }

        public void Dispose() => Stop();

        private void ThreadMain()
        {
            bool reportedNotFound = false;
            bool reportedOpenFail = false;
            byte[] buffer = new byte[128];

            while (!_stopRequested)
            {
                HidDevice? device = FindDualSense();
                if (device == null)
                {
                    if (!reportedNotFound)
                    {
                        StatusMessage?.Invoke("Waiting for DualSense (USB or Bluetooth)...");
                        reportedNotFound = true;
                    }
                    Thread.Sleep(500);                    // fél másodpercenként újrapróbálkozik
                    continue;
                }

                if (!device.TryOpen(out HidStream stream))
                {
                    if (!reportedOpenFail)
                        StatusMessage?.Invoke("DualSense found but cannot be opened. If HidHide is active, " +
                                          "this application must be on the HidHide whitelist.");
                    reportedOpenFail = true;
                    Thread.Sleep(500);
                    continue;
                }

                reportedNotFound = false;
                reportedOpenFail = false;
                bool bluetooth = device.GetMaxInputReportLength() > 64;
                int maxLen = device.GetMaxInputReportLength();
                if (buffer.Length < maxLen) buffer = new byte[maxLen];

                lock (_streamLock) { _stream = stream; }

                try
                {
                    if (bluetooth)
                        EnableFullBluetoothReport(device, stream);

                    stream.ReadTimeout = 500;             // 500 ms időkorlát → a leállítási kérés gyorsan észlelhető
                    DevicePath = device.DevicePath;
                    ConnectionType = bluetooth ? "Bluetooth" : "USB";
                    IsConnected = true;
                    ConnectionChanged?.Invoke(true, ConnectionType);
                    StatusMessage?.Invoke("DualSense opened (" + ConnectionType + ").");

                    ReadLoop(stream, buffer, maxLen, bluetooth);
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException
                                           || ex is InvalidOperationException || ex is UnauthorizedAccessException)
                {
                    // A kapcsolat megszakadt (kábel kihúzva, Bluetooth bontva, HidHide elrejtette stb.)
                }
                finally
                {
                    lock (_streamLock)
                    {
                        try { stream.Dispose(); } catch { }
                        _stream = null;
                    }

                    if (IsConnected)
                    {
                        IsConnected = false;
                        ConnectionChanged?.Invoke(false, ConnectionType);
                        if (!_stopRequested)
                            StatusMessage?.Invoke("DualSense disconnected. Searching again...");
                    }
                }

                if (!_stopRequested)
                    Thread.Sleep(300);                    // rövid várakozás, majd újrakeresés (F10)
            }
        }

        private void ReadLoop(HidStream stream, byte[] buffer, int maxLen, bool bluetooth)
        {
            int shortReports = 0;
            while (!_stopRequested)
            {
                int n;
                try
                {
                    n = stream.Read(buffer, 0, maxLen);   // blokkoló olvasás
                }
                catch (TimeoutException)
                {
                    continue;                             // az időkorlát lejárta nem hiba
                }

                if (n <= 0) continue;

                // Bluetooth-on az inicializálás előtti rövidített (0x01) riportokat kihagyjuk.
                if (bluetooth && buffer[0] != 0x31)
                {
                    if (++shortReports == 500)
                        StatusMessage?.Invoke("Bluetooth: only short reports (ID 0x" + buffer[0].ToString("X2") +
                                              ") received, full report 0x31 not enabled. Try reconnecting the controller.");
                    continue;
                }

                if (TryParse(buffer, n, out DualSenseState state, out int dataOffset))
                    ReportReceived?.Invoke(in state, buffer, n, dataOffset);
            }
        }

        /// <summary>
        /// A 0x05 jellemzőriport lekérdezése: a mellékhatása, hogy a kontroller átáll a teljes,
        /// 0x31 azonosítójú Bluetooth-riportra (F2, a Sony hid-playstation meghajtója alapján).
        /// </summary>
        private void EnableFullBluetoothReport(HidDevice device, HidStream stream)
        {
            // A puffer méretének a kontroller legnagyobb jellemzőriportjához kell igazodnia,
            // különben a Windows elutasíthatja a lekérdezést.
            int len = 41;
            try { len = Math.Max(len, device.GetMaxFeatureReportLength()); } catch { }

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    var feature = new byte[len];
                    feature[0] = 0x05;
                    stream.GetFeature(feature);
                    return;
                }
                catch (Exception ex)
                {
                    if (attempt == 3)
                        StatusMessage?.Invoke("Bluetooth init (feature report 0x05) failed: " + ex.Message);
                    else
                        Thread.Sleep(100);
                }
            }
        }

        private static HidDevice? FindDualSense()
        {
            try
            {
                foreach (HidDevice d in DeviceList.Local.GetHidDevices(SonyVendorId))
                {
                    if (d.ProductID != DualSenseProductId && d.ProductID != DualSenseEdgeProductId)
                        continue;

                    int maxIn;
                    try { maxIn = d.GetMaxInputReportLength(); }
                    catch { continue; }

                    // Csak a játékvezérlő-adatokat hordozó interfész (legalább 64 bájtos bemeneti riport)
                    if (maxIn >= 64)
                        return d;
                }
            }
            catch
            {
                // Eszközfelsorolási hiba – a következő körben újrapróbáljuk
            }
            return null;
        }

        #endregion

        /// <summary>A rendszerben található Sony HID-eszközök listája (hibakereséshez).</summary>
        public static List<string> ListSonyDevices()
        {
            var list = new List<string>();
            foreach (HidDevice d in DeviceList.Local.GetHidDevices(SonyVendorId))
            {
                var sb = new StringBuilder();
                sb.Append("VID 0x").Append(d.VendorID.ToString("X4"))
                  .Append("  PID 0x").Append(d.ProductID.ToString("X4"));
                try { sb.Append("  ").Append(d.GetProductName()); } catch { }
                try { sb.Append("  maxIn=").Append(d.GetMaxInputReportLength()); } catch { }
                sb.Append("  ").Append(d.DevicePath);
                list.Add(sb.ToString());
            }
            return list;
        }

        #region [AI2] MI-vel átírva – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – TryParse: USB / Bluetooth riport értelmezése (a régi saját bájtkiolvasás alapján)

        /// <summary>
        /// A riport értelmezése. USB: 0x01, legalább 64 bájt, adatblokk az 1. bájttól.
        /// Bluetooth: 0x31, adatblokk a 2. bájttól. Minden más riportot figyelmen kívül hagy.
        /// </summary>
        public static bool TryParse(byte[] raw, int length, out DualSenseState state, out int dataOffset)
        {
            state = default;
            dataOffset = 0;

            int b;
            if (raw[0] == 0x01 && length >= 64) b = 1;          // USB
            else if (raw[0] == 0x31 && length >= 12) b = 2;     // Bluetooth (teljes riport)
            else return false;

            byte lx = raw[b + 0];
            byte ly = raw[b + 1];
            byte rx = raw[b + 2];
            byte ry = raw[b + 3];
            byte l2 = raw[b + 4];
            byte r2 = raw[b + 5];
            // raw[b + 6] = SEQ (a kiesésdetektálás a koordináló rétegben használja)
            byte b1 = raw[b + 7];
            byte b2 = raw[b + 8];
            byte b3 = raw[b + 9];

            PsButtons btn = PsButtons.None;

            // Gombok 1: alsó 4 bit D-pad (hat), felső 4 bit Square, Cross, Circle, Triangle
            if ((b1 & 0x10) != 0) btn |= PsButtons.Square;
            if ((b1 & 0x20) != 0) btn |= PsButtons.Cross;
            if ((b1 & 0x40) != 0) btn |= PsButtons.Circle;
            if ((b1 & 0x80) != 0) btn |= PsButtons.Triangle;

            // D-pad: 0 = fel, óramutató szerint 45 fokonként, 8 = semleges
            int hat = b1 & 0x0F;
            if (hat == 0 || hat == 1 || hat == 7) btn |= PsButtons.DPadUp;
            if (hat == 1 || hat == 2 || hat == 3) btn |= PsButtons.DPadRight;
            if (hat == 3 || hat == 4 || hat == 5) btn |= PsButtons.DPadDown;
            if (hat == 5 || hat == 6 || hat == 7) btn |= PsButtons.DPadLeft;

            // Gombok 2: L1, R1, L2, R2 (digitális), Create, Options, L3, R3
            if ((b2 & 0x01) != 0) btn |= PsButtons.L1;
            if ((b2 & 0x02) != 0) btn |= PsButtons.R1;
            if ((b2 & 0x04) != 0) btn |= PsButtons.L2Digital;
            if ((b2 & 0x08) != 0) btn |= PsButtons.R2Digital;
            if ((b2 & 0x10) != 0) btn |= PsButtons.Create;
            if ((b2 & 0x20) != 0) btn |= PsButtons.Options;
            if ((b2 & 0x40) != 0) btn |= PsButtons.L3;
            if ((b2 & 0x80) != 0) btn |= PsButtons.R3;

            // Gombok 3: PS, érintőpad, némítás
            if ((b3 & 0x01) != 0) btn |= PsButtons.PS;
            if ((b3 & 0x02) != 0) btn |= PsButtons.Touchpad;
            if ((b3 & 0x04) != 0) btn |= PsButtons.Mute;

            state = new DualSenseState(lx, ly, rx, ry, l2, r2, btn);
            dataOffset = b;
            return true;
        }

        #endregion
    }
}
