// PS5controllermapperdemo – a virtuális Xbox 360 kontroller kezelése ViGEmBus-szal (szakdolgozat 6.6. alfejezet)
//
// A régi prototípusban ez csak "tervezett" (placeholder) backend volt, valódi ViGEm-hívások nélkül.
// A teljes osztály MI segítségével készült:
//   [AI2] Anthropic, Claude (Claude Opus 5.5), 2026. 10. 19.

using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using PS5controllermapperdemo.Models;

namespace PS5controllermapperdemo.Services
{
    #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – VirtualPadService (ViGEm)

    public sealed class VirtualPadService : IDisposable
    {
        private const int MaxAttempts = 3;
        private const int RetryDelayMs = 400;

        private readonly object _sync = new();
        private ViGEmClient? _client;
        private IXbox360Controller? _pad;

        public bool IsActive { get; private set; }

        /// <summary>
        /// Egyetlen, tartós virtuális Xbox 360 kontroller létrehozása.
        /// A ViGEmBus első csatlakozása időnként átmeneti hibát ad, ezért legfeljebb 3 próbálkozás, 400 ms szünettel.
        /// </summary>
        public bool TryStart(out string error)
        {
            error = string.Empty;
            lock (_sync)
            {
                if (IsActive) return true;

                for (int attempt = 1; attempt <= MaxAttempts; attempt++)
                {
                    try
                    {
                        _client = new ViGEmClient();
                        _pad = _client.CreateXbox360Controller();
                        _pad.AutoSubmitReport = false;   // a teljes állapot egyetlen SubmitReport hívással megy ki
                        _pad.Connect();
                        IsActive = true;
                        return true;
                    }
                    catch (Exception ex)
                    {
                        Cleanup();
                        error = ex.Message;
                        if (attempt < MaxAttempts)
                            Thread.Sleep(RetryDelayMs);
                    }
                }

                error = "ViGEmBus is not available (is the driver installed?): " + error;
                return false;
            }
        }

        /// <summary>A teljes állapot beállítása, majd egyetlen SubmitReport hívás (olvasószálról hívva).</summary>
        public void Submit(in XInputReport r)
        {
            lock (_sync)
            {
                var pad = _pad;
                if (!IsActive || pad == null) return;

                XButtons b = r.Buttons;
                pad.SetButtonState(Xbox360Button.Up, (b & XButtons.DPadUp) != 0);
                pad.SetButtonState(Xbox360Button.Down, (b & XButtons.DPadDown) != 0);
                pad.SetButtonState(Xbox360Button.Left, (b & XButtons.DPadLeft) != 0);
                pad.SetButtonState(Xbox360Button.Right, (b & XButtons.DPadRight) != 0);
                pad.SetButtonState(Xbox360Button.Start, (b & XButtons.Start) != 0);
                pad.SetButtonState(Xbox360Button.Back, (b & XButtons.Back) != 0);
                pad.SetButtonState(Xbox360Button.LeftThumb, (b & XButtons.LeftThumb) != 0);
                pad.SetButtonState(Xbox360Button.RightThumb, (b & XButtons.RightThumb) != 0);
                pad.SetButtonState(Xbox360Button.LeftShoulder, (b & XButtons.LB) != 0);
                pad.SetButtonState(Xbox360Button.RightShoulder, (b & XButtons.RB) != 0);
                pad.SetButtonState(Xbox360Button.Guide, (b & XButtons.Guide) != 0);
                pad.SetButtonState(Xbox360Button.A, (b & XButtons.A) != 0);
                pad.SetButtonState(Xbox360Button.B, (b & XButtons.B) != 0);
                pad.SetButtonState(Xbox360Button.X, (b & XButtons.X) != 0);
                pad.SetButtonState(Xbox360Button.Y, (b & XButtons.Y) != 0);

                pad.SetSliderValue(Xbox360Slider.LeftTrigger, r.LeftTrigger);
                pad.SetSliderValue(Xbox360Slider.RightTrigger, r.RightTrigger);

                pad.SetAxisValue(Xbox360Axis.LeftThumbX, r.ThumbLX);
                pad.SetAxisValue(Xbox360Axis.LeftThumbY, r.ThumbLY);
                pad.SetAxisValue(Xbox360Axis.RightThumbX, r.ThumbRX);
                pad.SetAxisValue(Xbox360Axis.RightThumbY, r.ThumbRY);

                pad.SubmitReport();
            }
        }

        /// <summary>A virtuális kontroller megszüntetése (kikapcsoláskor vagy kilépéskor).</summary>
        public void Stop()
        {
            lock (_sync)
            {
                Cleanup();
            }
        }

        private void Cleanup()
        {
            IsActive = false;
            try { _pad?.Disconnect(); } catch { }
            _pad = null;
            try { _client?.Dispose(); } catch { }
            _client = null;
        }

        public void Dispose() => Stop();
    }

    #endregion
}
