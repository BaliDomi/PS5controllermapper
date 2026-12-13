# PS5controllermapper

DualSense (PlayStation 5) kontroller bemeneti jeleinek átalakítása XInput-kompatibilis, virtuális Xbox 360 kontrollerré Windows alatt.

A szakdolgozat melléklete:
*DualSense-kontroller bemeneti jeleinek átalakítása XInput-kompatibilis formátumra virtuális eszköz segítségével*.
Szerző: Bali Dominik, Óbudai Egyetem, Alba Regia Kar, 2026.

## Működés röviden

- A program USB-n vagy Bluetooth-on beolvassa a DualSense kontroller jeleit (HidSharp).
- A gombokat és tengelyeket Xbox 360 kontroller formátumra alakítja, az arcgombok kiosztása profilokkal módosítható.
- Az átalakított állapotot egy virtuális Xbox 360 kontrolleren keresztül adja át a játékoknak (ViGEmBus).
- A fizikai DualSense-t elrejti a játékok elől, hogy ne legyen kettős bemenet (HidHide).
- A működést méri és CSV-fájlokba naplózza (riportgyakoriság, feldolgozási idő, kiesett riportok, gombesemények, tengelyértékek).
- A jelfeldolgozás külön szálon fut, a felület és a naplózás nem lassítja.

## A projekt felépítése

| Állomány | Feladat |
|---|---|
| `Models/InputModels.cs` | adatmodellek: `PsButtons` és `XButtons` bitmaszkok, `DualSenseState`, `XInputReport`, profilok |
| `Services/DualSenseReader.cs` | a kontroller keresése, megnyitása, riportok olvasása és értelmezése |
| `Services/MappingService.cs` | DualSense → Xbox 360 leképezés, profilkezelés |
| `Services/VirtualPadService.cs` | a virtuális Xbox 360 kontroller kezelése (ViGEm) |
| `Services/HidHideService.cs` | a fizikai kontroller elrejtése (HidHideCLI) |
| `Services/MeasurementLogger.cs` | mérési adatok pufferelése és CSV-be írása |
| `MainWindow.xaml(.cs)` | felhasználói felület, a komponensek összekapcsolása, statisztikák |

## Rendszerkövetelmények

- Windows 10 vagy 11 (64 bites)
- .NET 8 Desktop Runtime (fejlesztéshez .NET 8 SDK, Visual Studio 2022/2026)
- [ViGEmBus](https://github.com/nefarius/ViGEmBus) meghajtó (1.22.0) – a virtuális kontrollerhez
- [HidHide](https://github.com/nefarius/HidHide) (1.5.230) – a fizikai kontroller elrejtéséhez, **rendszergazdai jogosultsággal**
- DualSense vagy DualSense Edge kontroller, USB-C kábel vagy Bluetooth-adapter

NuGet-csomagok (a Visual Studio fordításkor automatikusan letölti):
`HidSharp 2.1.0`, `Nefarius.ViGEm.Client 1.21.256`.

## Fordítás és futtatás

1. Nyisd meg a `PS5controllermapperdemo.slnx` fájlt Visual Studióban.
2. Build → Build Solution (a NuGet-csomagok visszaállítása automatikus).
3. Futtatás (F5). A HidHide-elrejtéshez a Visual Studiót vagy az exe-t rendszergazdaként kell indítani.

Parancssorból: `dotnet build PS5controllermapperdemo/PS5controllermapperdemo.csproj -c Release`

## Mérési naplók

A „Mérés rögzítése (CSV)” bekapcsolásakor az alkalmazás az asztalon létrehozza a `ControllerMapperMeresek` mappát, és időbélyeges fájlokat ír bele (pontosvesszővel elválasztva, UTF-8):

| Fájl | Oszlopok | Gyakoriság |
|---|---|---|
| `esemenyek_ÉÉÉÉHHNN_ÓÓPPMP.csv` | Idobelyeg; Tipus; Adat | eseményenként |
| `teljesitmeny_ÉÉÉÉHHNN_ÓÓPPMP.csv` | Idobelyeg; Riport_per_mp; Kuldott_per_mp; Atlag_feldolgozas_us; Max_feldolgozas_us; Osszes_kimaradt_riport | másodpercenként |
| `tengelyek_ÉÉÉÉHHNN_ÓÓPPMP.csv` | Idobelyeg; PS_LX…PS_R2; X_LX…X_RT | kb. 20 minta/s |

A dolgozatban felhasznált mérési fájlok a [`Meresek`](Meresek/) mappában találhatók. A 7.3. alfejezetben bemutatott hibás Bluetooth-mérés eseménynaplója mérete miatt tömörítve szerepel (`esemenyek_20261019_105924_BT_hibas.zip`).

## Mesterséges intelligencia használata

A programkód egyes részei MI-eszköz segítségével készültek, illetve lettek átírva (a dolgozatban: **[AI2]**):

> Anthropic, Claude, Claude Opus 5.5, az alkalmazás programkódjának javítása, átírása és kiegészítése C# nyelven (.NET 8, WPF): a korábbi saját kód instabil részeinek javítása, valamint a kontroller jeleit CSV-fájlokba naplózó funkció és a hozzá tartozó felhasználói felület elkészítése; ide tartozik a 6.9. alfejezetben bemutatott kódrészlet is. A kód működését saját teszteléssel ellenőriztem, 2026. 10. 19.

Az eredeti forráskód elvesztése miatt az ebben a tárolóban közzétett kódot a dolgozatban leírt terv alapján, ugyanezzel az MI-eszközzel állítottam helyre 2026. 12. 13-án, működését saját teszteléssel ellenőriztem. A mérési naplófájlok (`Meresek` mappa) az eredeti, 2026. októberi mérésekből származnak.

A kódban az érintett részek `#region` blokkokkal vannak jelölve, így Visual Studióban egyben összecsukhatók és kereshetők:

```csharp
#region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – ...
    ...
#endregion
```

A XAML-fájlban ugyanez megjegyzésként szerepel (`<!-- # [AI2] ... -->`). A jelölt részek:

| Állomány | MI-vel készült / átírt rész |
|---|---|
| `Services/MeasurementLogger.cs` | a teljes CSV-naplózó |
| `Services/DualSenseReader.cs` | dedikált olvasószál, újracsatlakozás, Bluetooth-inicializálás; a riport-értelmezés átírása |
| `Services/VirtualPadService.cs` | a teljes ViGEm-integráció |
| `Services/HidHideService.cs` | a teljes HidHide-integráció |
| `Services/MappingService.cs` | a `Map` metódus és a tengelyátalakítás átírása |
| `Models/InputModels.cs` | a bitmaszkos, `readonly record struct` adatmodellek |
| `MainWindow.xaml.cs` | szálak közötti megosztott állapot, riportfeldolgozás és időmérés, kiesésdetektálás (6.9.), statisztika és CSV-flush, kapcsolók, biztonságos leállás |
| `MainWindow.xaml` | a felület |

A gombkiosztási profilok (Default / Swapped / Custom) és az arcgomb-leképezés logikája a korábbi, saját prototípusból származik.

## Felhasznált nyílt forráskódú komponensek

- [HidSharp](https://www.nuget.org/packages/HidSharp) – HID-eszközök elérése
- [Nefarius.ViGEm.Client](https://www.nuget.org/packages/Nefarius.ViGEm.Client) – ViGEmBus-kliens
- A DualSense riportformátuma a Sony [hid-playstation](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-playstation.c) Linux-meghajtója alapján.
