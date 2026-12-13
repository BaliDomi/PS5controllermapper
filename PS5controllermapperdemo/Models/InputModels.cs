// PS5controllermapperdemo – adatmodellek (szakdolgozat 6.2. alfejezet)
//
// Az MI-vel készült / átírt részek #region blokkokkal vannak jelölve:
//   [AI2] Anthropic, Claude (Claude Opus 5.5), 2026. 10. 19.
// A régi (prototípus) projektben a ControllerState / XboxControllerState osztályok
// bool mezőkkel tárolták a gombokat; ezeket az MI segítségével bitmaszkos,
// readonly record struct típusokra írtam át.

namespace PS5controllermapperdemo.Models
{
    #region [AI2] MI-vel átírva – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – bitmaszkos gombmodellek

    /// <summary>
    /// A DualSense gombjai egy-egy bitként. Tetszőleges gombkombináció egyetlen 32 bites értékben tárolható.
    /// </summary>
    [Flags]
    public enum PsButtons : uint
    {
        None = 0,
        Cross = 1u << 0,
        Circle = 1u << 1,
        Square = 1u << 2,
        Triangle = 1u << 3,
        L1 = 1u << 4,
        R1 = 1u << 5,
        L2Digital = 1u << 6,
        R2Digital = 1u << 7,
        Create = 1u << 8,
        Options = 1u << 9,
        L3 = 1u << 10,
        R3 = 1u << 11,
        PS = 1u << 12,
        Touchpad = 1u << 13,
        Mute = 1u << 14,
        DPadUp = 1u << 15,
        DPadDown = 1u << 16,
        DPadLeft = 1u << 17,
        DPadRight = 1u << 18,
    }

    /// <summary>
    /// Az Xbox 360 kontroller gombjai. Az értékek megegyeznek a valódi XInput wButtons mező bitértékeivel.
    /// </summary>
    [Flags]
    public enum XButtons : ushort
    {
        None = 0,
        DPadUp = 0x0001,
        DPadDown = 0x0002,
        DPadLeft = 0x0004,
        DPadRight = 0x0008,
        Start = 0x0010,
        Back = 0x0020,
        LeftThumb = 0x0040,
        RightThumb = 0x0080,
        LB = 0x0100,
        RB = 0x0200,
        Guide = 0x0400,
        A = 0x1000,
        B = 0x2000,
        X = 0x4000,
        Y = 0x8000,
    }

    /// <summary>
    /// A beolvasott DualSense-állapot: nyers 0–255 tengely- és ravaszértékek, valamint a gombok bitmaszkja.
    /// Értéktípus, megváltoztathatatlan, a fordító generálja az egyenlőségvizsgálatot.
    /// </summary>
    public readonly record struct DualSenseState(
        byte LX, byte LY, byte RX, byte RY,
        byte L2, byte R2,
        PsButtons Buttons);

    /// <summary>
    /// A virtuális Xbox 360 kontrollernek átadandó XInput-állapot.
    /// </summary>
    public readonly record struct XInputReport(
        XButtons Buttons,
        byte LeftTrigger, byte RightTrigger,
        short ThumbLX, short ThumbLY,
        short ThumbRX, short ThumbRY)
    {
        /// <summary>
        /// Az állapot átalakítása a valódi, USB-s Xbox 360 kontroller 20 bájtos XUSB-riportjára (6.2. táblázat).
        /// Csak hibakeresési megjelenítésre szolgál.
        /// </summary>
        public byte[] ToBytes()
        {
            var b = new byte[20];
            b[0] = 0x00;                       // üzenettípus
            b[1] = 0x14;                       // hossz (20)
            ushort w = (ushort)Buttons;
            b[2] = (byte)(w & 0xFF);
            b[3] = (byte)(w >> 8);
            b[4] = LeftTrigger;
            b[5] = RightTrigger;
            WriteInt16(b, 6, ThumbLX);
            WriteInt16(b, 8, ThumbLY);
            WriteInt16(b, 10, ThumbRX);
            WriteInt16(b, 12, ThumbRY);
            // 14–19: kitöltés
            return b;
        }

        private static void WriteInt16(byte[] b, int offset, short value)
        {
            b[offset] = (byte)(value & 0xFF);
            b[offset + 1] = (byte)((value >> 8) & 0xFF);
        }
    }

    #endregion

    // A profilok és az arcgomb-célok a régi, saját prototípusból (MappingProfile, XboxFaceButton) származnak.

    /// <summary>Gombkiosztási profilok (5.5. alfejezet).</summary>
    public enum MappingProfile
    {
        Default = 0,
        Swapped = 1,
        Custom = 2,
    }

    /// <summary>Az arcgombok lehetséges Xbox-célgombjai.</summary>
    public enum XboxFaceButton
    {
        A = 0,
        B = 1,
        X = 2,
        Y = 3,
    }

    /// <summary>
    /// Az arcgombok kiosztása. Megváltoztathatatlan: a felület szála mindig új példányt hoz létre,
    /// és egyetlen referencia-értékadással cseréli le (6.5. alfejezet).
    /// </summary>
    public sealed class MappingConfiguration
    {
        public XboxFaceButton CrossTarget { get; }
        public XboxFaceButton CircleTarget { get; }
        public XboxFaceButton SquareTarget { get; }
        public XboxFaceButton TriangleTarget { get; }

        public MappingConfiguration(XboxFaceButton cross, XboxFaceButton circle,
                                    XboxFaceButton square, XboxFaceButton triangle)
        {
            CrossTarget = cross;
            CircleTarget = circle;
            SquareTarget = square;
            TriangleTarget = triangle;
        }

        /// <summary>Alapértelmezett, pozíció szerinti kiosztás.</summary>
        public static MappingConfiguration Default { get; } =
            new(XboxFaceButton.A, XboxFaceButton.B, XboxFaceButton.X, XboxFaceButton.Y);

        /// <summary>Felcserélt kiosztás (Cross → B, Circle → A, Square → Y, Triangle → X).</summary>
        public static MappingConfiguration Swapped { get; } =
            new(XboxFaceButton.B, XboxFaceButton.A, XboxFaceButton.Y, XboxFaceButton.X);
    }
}
