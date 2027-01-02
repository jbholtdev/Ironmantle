namespace Ironmantle.Controls;

public static partial class HudArt
{
    // Battlefield labels use the same 40-unit artboard as the Group icons.
    public static readonly ArtShape[] Rooted =
    [
        new("M10 22 C0 22 0 10 9 10 C11 -1 28 -2 31 10 C40 10 40 22 30 22 Z", "#54AD50", "#CDF89C", 1.7, true, false, 0, false),
        new("M6 14 Q6 11 12 11 C12 3 24 1 27 9 Q19 6 17 14 Q13 11 6 14 Z", "#A6EB6D", null, 0, false, false, 0, false),
        new("M17 28 V21 L10 15 L18 18 L20 10 L22 18 L31 14 L23 22 V28 Z", "#FFD18A", "#674527", 1.4, true, false, 0, false),
        new("M20 24 V37 M20 26 L13 30 L8 30 L3 35 M14 30 L11 37 M20 26 L27 30 L32 30 L37 35 M26 30 L29 37", null, "#FFD18A", 3.6, true, false, 0, false)
    ];

    public static readonly ArtShape[] Bound =
    [
        new("M18 10 L23 5 A8.5 8.5 0 0 1 35 17 L30 22 M10 18 L5 23 A8.5 8.5 0 0 0 17 35 L22 30", null, "#9CCAFB", 5.4, true, false, 0, false),
        new("M18 9 L23 4 Q28 0 33 3 M9 18 L4 23 Q0 28 3 33", null, "#EFFAFF", 2.4, true, false, 0, false),
        new("M13 27 L27 13", null, "#E4F5FF", 5.4, true, false, 0, false)
    ];
}
