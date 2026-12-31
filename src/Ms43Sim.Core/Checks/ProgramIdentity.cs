using System.Security.Cryptography;

namespace Ms43Sim.Core;

/// <summary>
/// Which program a file holds (plan 4 R15): SHA-256 over file 0x10000–0x4FFE5 followed by
/// 0x50000–0x6FFFF, leaving out the 26-byte programming signature at 0x4FFE6–0x4FFFF that a flashing
/// tool writes. The car, release and E85CAMPORT files share the MS43X001 identity. The live-tuning overlay
/// (plan 6) is MS43X001 with hooks that change no RAM the checks read: the checks that read the firmware's
/// RAM run on both, and on no other program.
/// </summary>
public static class ProgramIdentity
{
    public const string Ms43X001 = "32141e6358bfbfa0cc58bf6bbab72516f04ea769afbbba67e572923e3bb10d35";

    /// <summary>
    /// The live-tuning overlay 8 (pops on lift-off), as tools/build_live_overlay_v8.py builds it. Its eight flashed pops
    /// settings at 0x4FF80 are calibration the owner writes into the bin, so they do not change which program it is.
    /// </summary>
    public const string Ms43X001LiveOverlayV8 = "8aa73c9a28926becfee02a6424de42151f7daa1902283c7e2fc231e659b4aeb1";

    /// <summary>
    /// The live-tuning overlay 8.5 (V8 with the pops throttle opening up to 20.0 deg TPS), as tools/build_live_overlay_v85.py
    /// builds it. Its flashed pops settings are calibration, as V8's are.
    /// </summary>
    public const string Ms43X001LiveOverlayV85 = "9765fe8be83a90bbe6c75c2c98cf07b446a45feb6e6157213852e677e2e94da9";

    /// <summary>
    /// The live-tuning overlay 9 (V8, the watched map and the LC/NLS/RAL triggers), as tools/build_live_overlay_v9.py
    /// builds it. Its flashed pops settings are calibration, as V8's are.
    /// </summary>
    public const string Ms43X001LiveOverlayV9 = "5906167bdfeb39851fe1d59b2c32eab4197d6ba63d5296be60906b14d05569c1";

    /// <summary>
    /// The live-tuning overlay 10 (V9, pops' throttle stabs and the downshift blip), as tools/build_live_overlay_v10.py
    /// builds it. Its flashed settings, groups 138..142 (40 bytes at 0x4FF80), are calibration, as V8's pops settings are.
    /// </summary>
    public const string Ms43X001LiveOverlayV10 = "51d7ddd61def3eaafd9453d2644a15b6630972fb447b5565f36ff34c5c8498fc";

    /// <summary>
    /// The live-tuning overlay 10.1 (V10 with the owner's pops and blip defaults, the rise allowed once stabbing and the
    /// blip lead), as tools/build_live_overlay_v10.py builds it since 2026-11-05. Its flashed settings are calibration.
    /// </summary>
    public const string Ms43X001LiveOverlayV101 = "309a5749ae0f856600d5170602b820841dd209e401f666e0f9c1a17125b3ed45";

    /// <summary>
    /// The live-tuning overlay 10.2 (V10.1 with the blip's spark cap above its target, ramped back toward advance after it,
    /// the real pops AFR and every AFR real, header minor 2), as tools/build_live_overlay_v10.py builds it since
    /// 2026-11-08 after the review: above the target the spark is the lower of the cap and the blip angle. Its flashed
    /// settings are calibration, and so are the stock start pre-injection and the X001 release's injector flow it
    /// carries (0x7DE64, 0x70E14, outside the program the identity covers).
    /// </summary>
    public const string Ms43X001LiveOverlayV102 = "b8bafce5f10d2b26a8095d7a71be094a634145bfd7a431bcc36c536c05de7173";

    /// <summary>
    /// V10.2's first build (453cd66), sent to the owner on 2026-11-08 before the review: a cap set above the blip angle
    /// fires that cap above the target.
    /// </summary>
    public const string Ms43X001LiveOverlayV102First = "42d0139998bbdd20ca73c49a208c0a29ec408dc60a54b057373d81f79636f4fd";

    /// <summary>
    /// The live-tuning overlay 10.3 (V10.2 without pops' throttle stabs: a window keeps pops' own opening and ends at a
    /// 160 rpm rise, group 139 reserved and 0, header minor 3; the spark ramped back after a blip), as tools/build_live_overlay_v10.py builds it since
    /// 2026-11-08. Its flashed settings are calibration, as V10.2's.
    /// </summary>
    public const string Ms43X001LiveOverlayV103 = "b7f5979312951b091c019e2d433b32e01de2c001e861f63ffae679c646603440";

    /// <summary>
    /// The live-tuning overlay 10.4 (V10.3 with the code review's fixes, 2026-11-09: the pops spark angle at most
    /// +30.0 deg, no blip under 800 rpm, a pops window's time in place before its flag; header minor 4), as
    /// tools/build_live_overlay.py builds it. Its flashed settings are V10.3's.
    /// </summary>
    public const string Ms43X001LiveOverlayV104 = "bb0c661eb8d7f87c628a7ae2fa35acf161b0893737b6a869c6644140ca077cdd";

    public const string Ms43X001LiveOverlayV105 = "db4acca302b8ae9f9431c04ea0737a5090ed4aac0c3ae8d188f6af9c7fa3e4d6";
    public const string Ms43X001LiveOverlayV11 = "f64375172bc4d215469c9fb9a25bac3a036cba7bdda7dcf754eea72c30697a02";
    public const string Ms43X001LiveOverlayV111 = "74c8bf8694be7c6ae4552a1d483d7fd67fc001f03d88a39a86924ec9bad18597";
    public const string Ms43X001LiveOverlay05Live = "fe9bbc52e8b612406ae4d3b17b8adc47ae25302232c7e098d7776b422620ad26";
    public const string Ms43X001LiveOverlay05Pedal = "9fc20edc0a29479f458801522b51831b6e22810baaee1fda7d5224669d06b12d";
    public const string Ms43X001LiveOverlay05Bench = "6bde164901d507de419f6d75103533e35888c3534db2cf02a9594052d3e4daac";
    public const string Ms43X001LiveOverlayV112 = "806af58bf0d988cbe8aeba834496172644764ed903f5fcafda76f68d0e839194";
    public const string Ms43X001LiveOverlay06Live = "a930cfe11f23ff2a9aa285ae47fec691197628ecd6be187a152efa311944e154";
    public const string Ms43X001LiveOverlay06Pedal = "0a391a45d51f28329c42e3e47bc17966923c3313ba965c464e917e9ceaf24675";
    public const string Ms43X001LiveOverlay06Bench = "d7c24b5c198019806f16b0476fc6cb965b5a183edd87476863fffa85c59a2741";
    public const string Ms43X001LiveOverlay061Single = "a4f89ae78bf7dfcf94bb6a77575b729a1c0ade35d64fc460c556edd8af85d345";
    public const string Ms43X001LiveOverlay061Live = "776aa1ee3e2fd2b5bc2ef63fc8ab469ac128c4a218427262003780005d3a5f99";
    public const string Ms43X001LiveOverlay061Pedal = "0a540a4646bb61224fe24e22c66c78f270522c867696b0a51e690d5852234979";
    public const string Ms43X001LiveOverlay061Bench = "8836da0490930e328375d600a22e7b1c8ff9e5b2014ca6ec50237fc8e5d98e31";

    public const string Ms43X001LiveOverlay065Single = "cdbb134758ba337f3f4af3ea2af067dc0fccd84d2809c973fd25b2e5aaef13a4";
    public const string Ms43X001LiveOverlay065Live = "f5906582fba9deb62334576c18d4efecedd0f5e76f929be9539f0632cb76b4e9";
    public const string Ms43X001LiveOverlay065Pedal = "fb05528e779bebe5cc884a8e1acb8fe62d31232063c65f936292c017d778d96b";
    public const string Ms43X001LiveOverlay065Bench = "439a14fd2964da53d54e89aab9f44513a234627c5b19c572a0881382b23c5cab";
    public const string Ms43X001LiveOverlay065BenchBrake = "9bdc6fb73a31103138d8b6261e582fdccdd8a339c4bbd6628d3b8d25331863c1";

    public const string Ms43X001LiveOverlay07Single = "ca3db3e813c53d3ec335ca59f41edbd3c40157f8847a9a1430d917c126b0d960";
    public const string Ms43X001LiveOverlay07Live = "ca59a0a987e9a71a6b625435107d2f76b51250ecfbebd5571ed433d3a4c8d20b";
    public const string Ms43X001LiveOverlay07Pedal = "c47c4c440f6c8c7e8f1657b48e916658d3e69acfecaf119ac92136eaab28cd51";

    static readonly byte[] PopsDefaults = [0x00, 0x14, 0x17, 0xB8, 0x32, 0x9E, 0x00, 0x14];

    /// <summary>V10's built settings: pops, pops stabs, the blip, its gears and tap, its gear ratios.</summary>
    static readonly byte[] V10Defaults =
    [
        0x00, 0x28, 0x17, 0xB8, 0x32, 0x9E, 0x64, 0x14, 0x14, 0x4B, 0x0F, 0x19, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x03, 0x1E, 0xBB, 0x0F, 0x4B, 0x19, 0x5A, 0x01, 0x01, 0x01, 0x00, 0x15, 0x28, 0x00, 0x00,
        0xE2, 0x86, 0x59, 0x43, 0x00, 0x00, 0x00, 0x00,
    ];

    /// <summary>V10.1's built settings, in the same five groups.</summary>
    static readonly byte[] V101Defaults =
    [
        0x00, 0x28, 0x00, 0xD2, 0x7D, 0x9E, 0x1E, 0x14, 0x14, 0x19, 0x0F, 0x19, 0x0F, 0x00, 0x00, 0x00,
        0x00, 0x03, 0x1E, 0xBB, 0x0F, 0x96, 0x19, 0x75, 0x01, 0x01, 0x01, 0x00, 0x15, 0x28, 0x0F, 0x00,
        0xE2, 0x86, 0x59, 0x43, 0x00, 0x00, 0x00, 0x00,
    ];

    /// <summary>V10.2's built settings: V10.1's with the pops AFR a real 7.0 (70); 141 byte 7, the cap angle, is 0 (−23.625°).</summary>
    static readonly byte[] V102Defaults =
    [
        0x00, 0x28, 0x00, 0x46, 0x7D, 0x9E, 0x1E, 0x14, 0x14, 0x19, 0x0F, 0x19, 0x0F, 0x00, 0x00, 0x00,
        0x00, 0x03, 0x1E, 0xBB, 0x0F, 0x96, 0x19, 0x75, 0x01, 0x01, 0x01, 0x00, 0x15, 0x28, 0x0F, 0x00,
        0xE2, 0x86, 0x59, 0x43, 0x00, 0x00, 0x00, 0x00,
    ];

    /// <summary>V10.3's built settings: V10.2's with group 139 reserved, all 0.</summary>
    static readonly byte[] V103Defaults =
    [
        0x00, 0x28, 0x00, 0x46, 0x7D, 0x9E, 0x1E, 0x14, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x03, 0x1E, 0xBB, 0x0F, 0x96, 0x19, 0x75, 0x01, 0x01, 0x01, 0x00, 0x15, 0x28, 0x0F, 0x00,
        0xE2, 0x86, 0x59, 0x43, 0x00, 0x00, 0x00, 0x00,
    ];

    public static string Of(FirmwareImage image)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(image.Bytes[0x10000..0x4FFE6]);
        sha.AppendData(image.Bytes[0x50000..0x70000]);
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    public static bool IsMs43X001(FirmwareImage image) => Of(image) == Ms43X001;

    /// <summary>The known program's name, or null.</summary>
    public static string? Name(FirmwareImage image) => Of(image) switch
    {
        Ms43X001 => "MS43X001",
        Ms43X001LiveOverlayV8 => "MS43X001 with the live-tuning overlay 8",
        Ms43X001LiveOverlayV85 => "MS43X001 with the live-tuning overlay 8.5",
        Ms43X001LiveOverlayV9 => "MS43X001 live overlay V9",
        Ms43X001LiveOverlayV10 => "MS43X001 live overlay V10",
        Ms43X001LiveOverlayV101 => "MS43X001 live overlay V10.1",
        Ms43X001LiveOverlayV102 => "MS43X001 live overlay V10.2",
        Ms43X001LiveOverlayV102First => "MS43X001 live overlay V10.2 (first build)",
        Ms43X001LiveOverlayV103 => "MS43X001 live overlay V10.3",
        Ms43X001LiveOverlayV104 => "MS43X001 live overlay V10.4",
        Ms43X001LiveOverlayV105 => "MS43X001 live overlay V10.5",
        Ms43X001LiveOverlayV11 => "MS43X001 live overlay V11",
        Ms43X001LiveOverlayV111 => "MS43X001 live overlay V11.1",
        Ms43X001LiveOverlay05Live => "MS43X001 live overlay 0.5 (live switch)",
        Ms43X001LiveOverlay05Pedal => "MS43X001 live overlay 0.5 (pedal switch)",
        Ms43X001LiveOverlay05Bench => "MS43X001 live overlay 0.5 (bench switch)",
        Ms43X001LiveOverlayV112 => "MS43X001 live overlay 0.6 (single slot)",
        Ms43X001LiveOverlay06Live => "MS43X001 live overlay 0.6 (live switch)",
        Ms43X001LiveOverlay06Pedal => "MS43X001 live overlay 0.6 (pedal switch)",
        Ms43X001LiveOverlay06Bench => "MS43X001 live overlay 0.6 (bench switch)",
        Ms43X001LiveOverlay061Single => "MS43X001 live overlay 0.6.1 (single slot)",
        Ms43X001LiveOverlay061Live => "MS43X001 live overlay 0.6.1 (live switch)",
        Ms43X001LiveOverlay061Pedal => "MS43X001 live overlay 0.6.1 (pedal switch)",
        Ms43X001LiveOverlay061Bench => "MS43X001 live overlay 0.6.1 (bench switch)",
        Ms43X001LiveOverlay065Single => "MS43X001 live overlay 0.6.5 (single slot)",
        Ms43X001LiveOverlay065Live => "MS43X001 live overlay 0.6.5 (live switch)",
        Ms43X001LiveOverlay065Pedal => "MS43X001 live overlay 0.6.5 (pedal switch)",
        Ms43X001LiveOverlay065Bench => "MS43X001 live overlay 0.6.5 (bench switch)",
        Ms43X001LiveOverlay065BenchBrake => "MS43X001 live overlay 0.6.5 (bench switch, LC brake)",
        Ms43X001LiveOverlay07Single => "MS43X001 live overlay 0.7 (single slot)",
        Ms43X001LiveOverlay07Live => "MS43X001 live overlay 0.7 (live switch)",
        Ms43X001LiveOverlay07Pedal => "MS43X001 live overlay 0.7 (pedal switch)",
        _ => OfWithFlashedPops(image) switch
        {
            Ms43X001LiveOverlayV8 => "MS43X001 with the live-tuning overlay 8",
            Ms43X001LiveOverlayV85 => "MS43X001 with the live-tuning overlay 8.5",
            Ms43X001LiveOverlayV9 => "MS43X001 live overlay V9",
            _ => OfWithFlashed(image, V10Defaults) == Ms43X001LiveOverlayV10 ? "MS43X001 live overlay V10"
                : OfWithFlashed(image, V101Defaults) == Ms43X001LiveOverlayV101 ? "MS43X001 live overlay V10.1"
                : OfWithFlashed(image, V102Defaults) switch
                {
                    Ms43X001LiveOverlayV102 => "MS43X001 live overlay V10.2",
                    Ms43X001LiveOverlayV102First => "MS43X001 live overlay V10.2 (first build)",
                    _ => OfWithFlashed(image, V103Defaults) switch
                    {
                        Ms43X001LiveOverlayV103 => "MS43X001 live overlay V10.3",
                        Ms43X001LiveOverlayV104 => "MS43X001 live overlay V10.4",
                        _ => null,
                    },
                },
        },
    };

    /// <summary>The identity with the V8 pops settings put back to their built values, and the checksums with them.</summary>
    static string OfWithFlashedPops(FirmwareImage image) => OfWithFlashed(image, PopsDefaults);

    /// <summary>The identity with the flashed settings from 0x4FF80 put back to their built values, and the checksums with them.</summary>
    static string OfWithFlashed(FirmwareImage image, byte[] defaults)
    {
        var bytes = image.Bytes.ToArray();
        defaults.CopyTo(bytes, 0x4FF80);
        Checksums.Fix(bytes);
        return Of(FirmwareImage.FromBytes(bytes));
    }

    /// <summary>The program keeps MS43X001's RAM: the checks that read it can run.</summary>
    public static bool HasMs43X001Ram(FirmwareImage image) => Name(image) is not null;
}
