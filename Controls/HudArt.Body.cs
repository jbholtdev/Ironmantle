namespace Ironmantle.Controls;

/// <summary>
/// What turns the figures round: the same outlines with a back, a spine and nerves on them. A class of its
/// own so that the shapes it borrows are ready first.
/// </summary>
public static class BodyArt
{
    /// <summary>One eye, 34 wide, centred on 0,0.</summary>
    public static readonly ArtShape[] Eye =
    [
        new("M-17 0 C-9 -11 9 -11 17 0 C9 9 -9 9 -17 0 Z", "#cfd6dc", "#a88b4d", 1.6, false, false, 0, false),
        new("M-7 -0.5 A7 7 0 1 1 7 -0.5 A7 7 0 1 1 -7 -0.5 Z", "#1d6f66", "#0b0d10", 1, false, false, 0, false),
        new("M-3 -0.5 A3 3 0 1 1 3 -0.5 A3 3 0 1 1 -3 -0.5 Z", "#0b0d10", null, 1, false, false, 0, false)
    ];

    /// <summary>The nerves, under the spine.</summary>
    private static readonly ArtShape Nerves = new(
        "M108 36 C116 38 122 40 126 46 C129 54 131 64 135 74 C137 80 139 86 141 94 M108 36 C100 38 94 40 90 46 C87 54 85 64 81 74 C79 80 77 86 75 94 " +
        "M108 52 C113 53 117 55 119 60 M108 52 C103 53 99 55 97 60 M108 64 C112 65 115 67 117 71 M108 64 C104 65 101 67 99 71 " +
        "M108 84 C113 90 117 98 117 110 C117 126 117 140 115 158 M108 84 C103 90 99 98 99 110 C99 126 99 140 101 158",
        null, "#e2c46a", 1.5, true, false, 0, false);

    private static readonly ArtShape Spine = new(
        "M105.2 29 H110.8 V32.4 H105.2 Z M104.8 34.6 H111.2 V38 H104.8 Z M104.4 40.2 H111.6 V43.6 H104.4 Z M104.2 45.8 H111.8 V49.2 H104.2 Z M104 51.4 H112 V54.8 H104 Z " +
        "M104 57 H112 V60.4 H104 Z M103.8 62.6 H112.2 V66 H103.8 Z M103.6 68.2 H112.4 V71.6 H103.6 Z M103.6 73.8 H112.4 V77.2 H103.6 Z M104.6 79.4 H111.4 L108 87 Z",
        "#dfe8e6", "#2f3d43", 0.8, false, false, 0, false);

    public static readonly ArtShape[] MaleBack =
    [
        HudArt.Male[0], HudArt.Male[1],
        new("M112 33 C118 36 124 40 125 46 C125 53 120 58 115 57 M104 33 C98 36 92 40 91 46 C91 53 96 58 101 57 M95.4 84 C100 82 105 84 108 88 C111 84 116 82 120.6 84 M108 88 V97 M92.6 98 C97 102 104 102 107 97 M123.4 98 C119 102 112 102 109 97 M112.6 128 C115 130 118 130 120.4 127.4 M103.4 128 C101 130 98 130 95.6 127.4 M116.4 134 C117.6 141 117 148 115.6 153 M99.6 134 C98.4 141 99 148 100.4 153", null, "#2f3d43", 0.8, true, false, 0, false),
        Nerves, Spine,
        new("M100.6 14 A7.4 10.4 0 1 1 115.4 14 A7.4 10.4 0 1 1 100.6 14 Z", "skin", "#c9d6d4", 0.8, false, false, 0, false),
        new("M100.4 13 C99.8 5 103 1.6 108 1.6 C113 1.6 116.2 5 115.6 13 C115.4 18 113 21.4 111.6 22.6 C109.4 21.6 106.6 21.6 104.4 22.6 C103 21.4 100.6 18 100.4 13 Z", "#5b4630", "#8a6d49", 0.6, false, false, 0, false)
    ];

    public static readonly ArtShape[] FemaleBack =
    [
        HudArt.Female[1], HudArt.Female[2],
        new("M111.6 38 C116 40 119.6 43 120 48 C120 54 116 57 112.8 56 M104.4 38 C100 40 96.4 43 96 48 C96 54 100 57 103.2 56 M95 84 C100 81 105 84 108 90 C111 84 116 81 121 84 M108 90 V99 M92.4 99 C97 104 104 104 107 99 M123.6 99 C119 104 112 104 109 99 M112 127 C114.4 129 117.4 129 119.6 126.4 M104 127 C101.6 129 98.6 129 96.4 126.4 M116 134 C117 141 116.4 148 115 153 M100 134 C99 141 99.6 148 101 153", null, "#2f3d43", 0.8, true, false, 0, false),
        Nerves, Spine,
        new("M108 1.4 C100.5 1.4 98.6 7 98.8 14 C99 21 97.4 28 97 35 C101 39.5 105 38 108 41 C111 38 115 39.5 119 35 C118.6 28 117 21 117.2 14 C117.4 7 115.5 1.4 108 1.4 Z", "#5b4630", "#8a6d49", 0.7, false, false, 0, false),
        new("M108 4 V34 M103.6 6 C102.4 16 103 26 101.4 34 M112.4 6 C113.6 16 113 26 114.6 34", null, "#7a6042", 0.8, true, false, 0, false)
    ];
}
