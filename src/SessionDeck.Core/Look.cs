namespace SessionDeck.Core;

/// <summary>A color theme for the application or for one terminal. Colors are 0xRRGGBB.</summary>
public sealed record Look(string Id, string Name, bool IsDark, uint Back, uint Side, uint Ink, uint Accent, uint[] Ansi)
{
    private static readonly uint[] Soft =
    [
        0x1E222B, 0xE5646A, 0x4CC38A, 0xE0B050, 0x6E9BFF, 0xB48EF0, 0x4CC9D9, 0xC9CED8,
        0x6B7283, 0xFF8086, 0x6BDDA5, 0xF7CB6B, 0x93B5FF, 0xCDB0FF, 0x7ADFEB, 0xF4F6FA,
    ];

    // Programs that assume a dark terminal write in white, so the light themes swap black and white.
    private static readonly uint[] Bright =
    [
        0xE4E6EA, 0xB3261E, 0x1C7A45, 0x8A5A00, 0x2F62D9, 0x7A3FC0, 0x0B7285, 0x3F4654,
        0x7C8393, 0xB3261E, 0x1C7A45, 0x8A5A00, 0x2F62D9, 0x7A3FC0, 0x0B7285, 0x1A1F2A,
    ];

    public static readonly IReadOnlyList<Look> All =
    [
        new("midnight", "Midnight", true, 0x14161B, 0x1A1D24, 0xE7E9EE, 0x6E9BFF, Soft)
        {
            Own = new(0x21252E, 0x252A34, 0x2C3342, 0x2A2F3A, 0xA4AABA, 0x7F8697, 0x4A64A0, 0x2B3A5E, 0xA9C2FF, 0x4A64A0, 0xE1E4EA),
        },
        new("carbon", "Carbon", true, 0x0E0E0F, 0x18181A, 0xE8E8E8, 0x8AB4F8, Soft),
        new("nord", "Nord", true, 0x2E3440, 0x282D38, 0xECEFF4, 0x88C0D0,
        [
            0x3B4252, 0xE08F96, 0xA3BE8C, 0xEBCB8B, 0x8FAFD1, 0xC39DBC, 0x88C0D0, 0xE5E9F0,
            0x7B88A1, 0xEDA3A9, 0xB5D19C, 0xF5DA9E, 0xA3C1E0, 0xD3B0CC, 0x9FD3E0, 0xFFFFFF,
        ]),
        new("dracula", "Dracula", true, 0x282A36, 0x21222C, 0xF8F8F2, 0xBD93F9,
        [
            0x21222C, 0xFF6E6E, 0x50FA7B, 0xF1FA8C, 0xBD93F9, 0xFF79C6, 0x8BE9FD, 0xF8F8F2,
            0x6F7DB0, 0xFF8585, 0x69FF94, 0xFFFFA5, 0xD6ACFF, 0xFF92DF, 0xA4FFFF, 0xFFFFFF,
        ]),
        new("forest", "Forest", true, 0x131A16, 0x19221D, 0xE2EBE4, 0x6FCF97, Soft),
        new("rose", "Rose", true, 0x1D1519, 0x261B21, 0xF2E8EC, 0xF28DB2, Soft),
        new("paper", "Paper", false, 0xFBFBFA, 0xF0F1F3, 0x1F2430, 0x2F62D9, Bright),
        new("sand", "Sand", false, 0xFBF5E6, 0xF1E9D5, 0x3A342A, 0x9A5210, Bright),
    ];

    /// <summary>Hand-picked shades; without them they are derived from the main colors.</summary>
    public Shades? Own { get; init; }

    public uint Raised => Own?.Raised ?? Mix(Side, Ink, 0.04);
    public uint Hover => Own?.Hover ?? Mix(Side, Ink, 0.06);
    public uint Chosen => Own?.Chosen ?? Mix(Side, Ink, 0.11);
    public uint Line => Own?.Line ?? Mix(Side, Ink, 0.10);
    public uint Ink2 => Own?.Ink2 ?? Mix(Ink, Side, IsDark ? 0.24 : 0.14);
    public uint Ink3 => Own?.Ink3 ?? Mix(Ink, Side, IsDark ? 0.36 : 0.24);
    public uint Focus => Own?.Focus ?? Mix(Accent, Back, 0.35);
    public uint Badge => Own?.Badge ?? Mix(Side, Accent, 0.22);
    public uint BadgeInk => Own?.BadgeInk ?? Mix(Accent, Ink, 0.5);
    public uint Selection => Own?.Selection ?? Mix(Back, Accent, IsDark ? 0.5 : 0.3);
    public uint Text => Own?.Text ?? Ink;
    public uint Warning => IsDark ? 0xF5B83Du : 0x8A5A00u;

    /// <summary>An unknown or missing theme falls back to the first one.</summary>
    public static Look Find(string? id) => All.FirstOrDefault(l => l.Id == id) ?? All[0];

    public static uint Mix(uint from, uint to, double share)
    {
        uint Channel(int shift) => (uint)Math.Round((from >> shift & 0xFF) * (1 - share) + (to >> shift & 0xFF) * share) << shift;
        return Channel(16) | Channel(8) | Channel(0);
    }

    /// <summary>WCAG contrast ratio between two colors, from 1 to 21.</summary>
    public static double Contrast(uint a, uint b)
    {
        static double Light(uint color)
        {
            static double Linear(uint c) => c / 255.0 is var v && v <= 0.03928 ? v / 12.92 : Math.Pow((c / 255.0 + 0.055) / 1.055, 2.4);
            return 0.2126 * Linear(color >> 16 & 0xFF) + 0.7152 * Linear(color >> 8 & 0xFF) + 0.0722 * Linear(color & 0xFF);
        }
        var (x, y) = (Light(a), Light(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}

public sealed record Shades(uint Raised, uint Hover, uint Chosen, uint Line, uint Ink2, uint Ink3, uint Focus, uint Badge, uint BadgeInk, uint Selection, uint Text);
