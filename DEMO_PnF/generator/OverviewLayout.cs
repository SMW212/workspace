using System.Drawing;

namespace DemoPnfGenerator
{
    internal struct StationBox
    {
        public string Name;
        public int Left;
        public int Top;
        public int Width;
        public int Height;

        public StationBox(string name, int left, int top, int width, int height)
        {
            Name = name;
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }
    }

    internal struct TrackBox
    {
        public string Name;
        public int Left;
        public int Top;
        public int Width;
        public int Height;
        public Color Fill;
        public Color Border;

        public TrackBox(
            string name, int left, int top, int width, int height,
            Color fill, Color border)
        {
            Name = name;
            Left = left;
            Top = top;
            Width = width;
            Height = height;
            Fill = fill;
            Border = border;
        }
    }

    internal static class OverviewLayout
    {
        public const int ZoneCount = 12;

        // Clockwise ring: Load=1, Build=5, Unload=9.
        public static readonly int[] SegmentX =
        {
            150, 150, 150, 390, 830, 1270,
            1660, 1660, 1660, 1270, 830, 390
        };

        public static readonly int[] SegmentY =
        {
            700, 500, 300, 165, 165, 165,
            300, 500, 700, 845, 845, 845
        };

        public static readonly StationBox[] Stations =
        {
            new StationBox("LOAD - Zone 1", 255, 650, 270, 120),
            new StationBox("BUILD - Zone 5", 735, 275, 300, 130),
            new StationBox("UNLOAD - Zone 9", 1350, 650, 270, 120)
        };

        public static readonly TrackBox[] Tracks =
        {
            new TrackBox("TrackTop", 150, 150, 1555, 70,
                Color.FromArgb(220, 178, 105), Color.FromArgb(130, 85, 30)),
            new TrackBox("TrackRight", 1645, 150, 70, 740,
                Color.FromArgb(220, 178, 105), Color.FromArgb(130, 85, 30)),
            new TrackBox("TrackReturn", 150, 830, 1565, 70,
                Color.FromArgb(185, 185, 185), Color.FromArgb(80, 80, 80)),
            new TrackBox("TrackLeft", 135, 150, 70, 750,
                Color.FromArgb(220, 178, 105), Color.FromArgb(130, 85, 30))
        };
    }
}
