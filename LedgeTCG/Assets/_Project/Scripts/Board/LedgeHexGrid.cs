using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// Rectangular brick-layer hex grid using odd-r offset coordinates
    /// (pointy-top hexes; odd rows shifted right by half a hex).
    /// Distinct from LedgeBoardGame's 49-space rosette.
    public sealed class LedgeHexGrid
    {
        private static readonly (int dc, int dr)[] EvenRowOffsets =
        {
            (+1, 0), (-1, 0),
            ( 0, -1), (-1, -1),
            ( 0, +1), (-1, +1),
        };

        private static readonly (int dc, int dr)[] OddRowOffsets =
        {
            (+1, 0), (-1, 0),
            (+1, -1), ( 0, -1),
            (+1, +1), ( 0, +1),
        };

        private readonly LedgeHexSpace[] spaces;
        private readonly Dictionary<int, List<int>> adjacency;

        public int Width { get; }
        public int Height { get; }
        public int SpaceCount => spaces.Length;
        public IReadOnlyList<LedgeHexSpace> Spaces => spaces;

        public LedgeHexGrid(int width, int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

            Width = width;
            Height = height;
            spaces = new LedgeHexSpace[width * height];
            adjacency = new Dictionary<int, List<int>>(spaces.Length);

            for (int row = 0; row < height; row++)
            {
                for (int col = 0; col < width; col++)
                {
                    int id = SpaceId(col, row);
                    spaces[id] = new LedgeHexSpace(id, col, row);
                }
            }

            for (int row = 0; row < height; row++)
            {
                for (int col = 0; col < width; col++)
                {
                    int id = SpaceId(col, row);
                    var offsets = (row & 1) == 0 ? EvenRowOffsets : OddRowOffsets;
                    var neighbors = new List<int>(6);
                    foreach (var (dc, dr) in offsets)
                    {
                        int nc = col + dc;
                        int nr = row + dr;
                        if (nc < 0 || nc >= width || nr < 0 || nr >= height) continue;
                        neighbors.Add(SpaceId(nc, nr));
                    }
                    adjacency[id] = neighbors;
                }
            }
        }

        public int SpaceId(int column, int row) => row * Width + column;

        public LedgeHexSpace GetSpace(int id) => spaces[id];

        public LedgeHexSpace GetSpace(int column, int row) => spaces[SpaceId(column, row)];

        public IReadOnlyList<int> Neighbors(int spaceId) => adjacency[spaceId];
    }
}
