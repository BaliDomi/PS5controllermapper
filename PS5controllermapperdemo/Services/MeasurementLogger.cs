// PS5controllermapperdemo – mérési adatok pufferelése és CSV-fájlokba írása (szakdolgozat 5.4. és 6.8. alfejezet)
//
// A teljes CSV-naplózó MI segítségével készült:
//   [AI2] Anthropic, Claude (Claude Opus 5.5), 2026. 10. 19.

using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace PS5controllermapperdemo.Services
{
    #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – MeasurementLogger (CSV-fájl logger)

    /// <summary>
    /// Az olvasószál csak szövegsorokat tesz zár nélküli várakozási sorokba (ConcurrentQueue);
    /// a lemezírást kizárólag a felület szála végzi a Flush metódusban, másodpercenként egyszer.
    /// </summary>
    public sealed class MeasurementLogger : IDisposable
    {
        public const string TimestampFormat = "HH:mm:ss.fff";
        private const char Sep = ';';

        private readonly ConcurrentQueue<string> _events = new();
        private readonly ConcurrentQueue<string> _performance = new();
        private readonly ConcurrentQueue<string> _axes = new();

        private StreamWriter? _eventWriter;
        private StreamWriter? _perfWriter;
        private StreamWriter? _axisWriter;
        private readonly object _fileLock = new();

        private volatile bool _isRunning;
        private volatile bool _axisLogging;

        public bool IsRunning => _isRunning;
        public bool AxisLogging => _axisLogging;
        public string? Folder { get; private set; }

        /// <summary>Mérés indítása: ControllerMapperMeresek mappa az asztalon, időbélyeges fájlok.</summary>
        public void Start(bool withAxes)
        {
            lock (_fileLock)
            {
                if (_isRunning) return;

                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                Folder = Path.Combine(desktop, "ControllerMapperMeresek");
                Directory.CreateDirectory(Folder);

                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                // UTF-8 BOM-mal, hogy a magyar Excel az ékezeteket helyesen jelenítse meg
                var enc = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

                _eventWriter = new StreamWriter(Path.Combine(Folder, "esemenyek_" + stamp + ".csv"), false, enc);
                _eventWriter.WriteLine("Idobelyeg;Tipus;Adat");

                _perfWriter = new StreamWriter(Path.Combine(Folder, "teljesitmeny_" + stamp + ".csv"), false, enc);
                _perfWriter.WriteLine("Idobelyeg;Riport_per_mp;Kuldott_per_mp;Atlag_feldolgozas_us;Max_feldolgozas_us;Osszes_kimaradt_riport");

                _axisWriter = new StreamWriter(Path.Combine(Folder, "tengelyek_" + stamp + ".csv"), false, enc);
                _axisWriter.WriteLine("Idobelyeg;PS_LX;PS_LY;PS_RX;PS_RY;PS_L2;PS_R2;X_LX;X_LY;X_RX;X_RY;X_LT;X_RT");

                _axisLogging = withAxes;
                _isRunning = true;
            }
            EnqueueEvent("Meres", "Naplozas elinditva");
            EnqueueEvent("Allapot", "Mérés elindítva, mentés ide: " + Folder);
        }

        public void SetAxisLogging(bool enabled) => _axisLogging = enabled;

        /// <summary>Esemény (gombváltás, állapotváltozás, kiesés). Nem blokkoló, olvasószálról is hívható.</summary>
        public void EnqueueEvent(string type, string data)
        {
            if (!_isRunning) return;
            _events.Enqueue(Now() + Sep + Escape(type) + Sep + Escape(data));
        }

        /// <summary>Másodpercenkénti teljesítménysor (UI-szálról).</summary>
        public void EnqueuePerformance(long reportsPerSec, long sentPerSec, double avgUs, double maxUs, long totalDropped)
        {
            if (!_isRunning) return;
            _performance.Enqueue(Now() + Sep + reportsPerSec + Sep + sentPerSec + Sep
                                 + avgUs.ToString("0.0") + Sep + maxUs.ToString("0.0") + Sep + totalDropped);
        }

        /// <summary>Kalibrációs tengelyminta (kb. 20 Hz-re ritkítva az olvasószálon).</summary>
        public void EnqueueAxes(byte psLx, byte psLy, byte psRx, byte psRy, byte psL2, byte psR2,
                                short xLx, short xLy, short xRx, short xRy, byte xLt, byte xRt)
        {
            if (!_isRunning || !_axisLogging) return;
            var sb = new StringBuilder(96);
            sb.Append(Now()).Append(Sep)
              .Append(psLx).Append(Sep).Append(psLy).Append(Sep).Append(psRx).Append(Sep).Append(psRy).Append(Sep)
              .Append(psL2).Append(Sep).Append(psR2).Append(Sep)
              .Append(xLx).Append(Sep).Append(xLy).Append(Sep).Append(xRx).Append(Sep).Append(xRy).Append(Sep)
              .Append(xLt).Append(Sep).Append(xRt);
            _axes.Enqueue(sb.ToString());
        }

        /// <summary>A pufferek lemezre írása. Kizárólag a felület szála hívja, másodpercenként egyszer.</summary>
        public void Flush()
        {
            lock (_fileLock)
            {
                if (_eventWriter == null || _perfWriter == null || _axisWriter == null) return;
                Drain(_events, _eventWriter);
                Drain(_performance, _perfWriter);
                Drain(_axes, _axisWriter);
            }
        }

        public void Stop()
        {
            if (!_isRunning) return;
            EnqueueEvent("Meres", "Naplozas leallitva");
            _isRunning = false;
            lock (_fileLock)
            {
                if (_eventWriter != null && _perfWriter != null && _axisWriter != null)
                {
                    Drain(_events, _eventWriter);
                    Drain(_performance, _perfWriter);
                    Drain(_axes, _axisWriter);
                }
                _eventWriter?.Dispose(); _eventWriter = null;
                _perfWriter?.Dispose(); _perfWriter = null;
                _axisWriter?.Dispose(); _axisWriter = null;
            }
        }

        public void Dispose() => Stop();

        private static void Drain(ConcurrentQueue<string> queue, StreamWriter writer)
        {
            bool any = false;
            while (queue.TryDequeue(out string? line))
            {
                writer.WriteLine(line);
                any = true;
            }
            if (any) writer.Flush();
        }

        private static string Now() => DateTime.Now.ToString(TimestampFormat);

        private static string Escape(string s) => s.Replace(';', ',').Replace('\n', ' ').Replace('\r', ' ');
    }

    #endregion
}
