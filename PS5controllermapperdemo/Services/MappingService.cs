// PS5controllermapperdemo – DualSense → Xbox 360 leképezés (szakdolgozat 5.5. és 6.5. alfejezet)
//
// Az arcgomb-profilok logikája a régi, saját prototípus MappingService osztályából származik.
// Az MI-vel átírt részek #region blokkokkal vannak jelölve:
//   [AI2] Anthropic, Claude (Claude Opus 5.5), 2026. 10. 19.

using PS5controllermapperdemo.Models;

namespace PS5controllermapperdemo.Services
{
    public sealed class MappingService
    {
        // A konfigurációt a felület szála cseréli, az olvasószál olvassa.
        // volatile referencia + atomi csere → nincs szükség zárra (5.3. alfejezet).
        private volatile MappingConfiguration _config = MappingConfiguration.Default;

        public MappingConfiguration Configuration
        {
            get => _config;
            set => _config = value ?? MappingConfiguration.Default;
        }

        /// <summary>A profilhoz tartozó konfiguráció (Custom esetén a megadott egyedi kiosztás).</summary>
        public static MappingConfiguration GetConfiguration(MappingProfile profile, MappingConfiguration? custom)
        {
            switch (profile)
            {
                case MappingProfile.Swapped:
                    return MappingConfiguration.Swapped;
                case MappingProfile.Custom:
                    return custom ?? MappingConfiguration.Default;
                case MappingProfile.Default:
                default:
                    return MappingConfiguration.Default;
            }
        }

        #region [AI2] MI-vel átírva – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – Map: tiszta függvény, bitmaszkos leképezés, tengelyátalakítás

        /// <summary>
        /// DualSenseState → XInputReport. Tiszta függvény: nincs be-/kimeneti művelet és halomfoglalás.
        /// </summary>
        public XInputReport Map(in DualSenseState s)
        {
            // A konfigurációt egyszer olvassuk ki, így egy riport feldolgozása közben nem változhat meg félúton.
            MappingConfiguration cfg = _config;
            PsButtons p = s.Buttons;
            XButtons x = XButtons.None;

            // Arcgombok – az aktív profil szerint
            if ((p & PsButtons.Cross) != 0) x |= ToXButton(cfg.CrossTarget);
            if ((p & PsButtons.Circle) != 0) x |= ToXButton(cfg.CircleTarget);
            if ((p & PsButtons.Square) != 0) x |= ToXButton(cfg.SquareTarget);
            if ((p & PsButtons.Triangle) != 0) x |= ToXButton(cfg.TriangleTarget);

            // Rögzített megfeleltetés (5.1. táblázat)
            if ((p & PsButtons.L1) != 0) x |= XButtons.LB;
            if ((p & PsButtons.R1) != 0) x |= XButtons.RB;
            if ((p & PsButtons.L3) != 0) x |= XButtons.LeftThumb;
            if ((p & PsButtons.R3) != 0) x |= XButtons.RightThumb;
            if ((p & PsButtons.Create) != 0) x |= XButtons.Back;
            if ((p & PsButtons.Options) != 0) x |= XButtons.Start;
            if ((p & PsButtons.PS) != 0) x |= XButtons.Guide;
            if ((p & PsButtons.DPadUp) != 0) x |= XButtons.DPadUp;
            if ((p & PsButtons.DPadDown) != 0) x |= XButtons.DPadDown;
            if ((p & PsButtons.DPadLeft) != 0) x |= XButtons.DPadLeft;
            if ((p & PsButtons.DPadRight) != 0) x |= XButtons.DPadRight;
            // Touchpad és Mute: nincs Xbox-megfelelő. L2Digital/R2Digital: a ravasz analóg értékként megy át.

            return new XInputReport(
                x,
                s.L2, s.R2,                          // ravaszok: 0–255 változatlanul
                ConvertAxis(s.LX, invert: false),
                ConvertAxis(s.LY, invert: true),     // Y tengely megfordítva
                ConvertAxis(s.RX, invert: false),
                ConvertAxis(s.RY, invert: true));
        }

        /// <summary>
        /// 0–255 (közép 128) → –32768…32767 (közép 0): a = (v − 128) · 257, Y tengelyen előjelváltás,
        /// végül korlátozás az előjeles 16 bites tartományra.
        /// </summary>
        public static short ConvertAxis(byte v, bool invert)
        {
            int a = (v - 128) * 257;
            if (invert) a = -a;
            if (a > short.MaxValue) a = short.MaxValue;
            if (a < short.MinValue) a = short.MinValue;
            return (short)a;
        }

        private static XButtons ToXButton(XboxFaceButton target) => target switch
        {
            XboxFaceButton.A => XButtons.A,
            XboxFaceButton.B => XButtons.B,
            XboxFaceButton.X => XButtons.X,
            XboxFaceButton.Y => XButtons.Y,
            _ => XButtons.None,
        };

        #endregion
    }
}
