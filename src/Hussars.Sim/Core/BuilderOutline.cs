using System;
using System.Collections.Generic;

namespace Hussars.Sim
{
    /// <summary>
    /// Where peasants stand to build a building: <c>_unit_CalcBuilderPoints</c> in <c>lib/unit.script</c>. The building's collision mask (cells of 0.5
    /// world units, rows from the north) is walked round its outline, starting at the top right corner of the first occupied cell and heading west with
    /// the building on the walker's left, and a point is dropped every <c>gc_BuilderDist</c> = 1.0 units of the walk, up to <c>gc_MaxBuilderCount</c> = 30.
    /// A point is an offset from the building's position: <c>((corner - size / 2) / 2)</c> in x and z. Only the outer outline is walked.
    /// </summary>
    public static class BuilderOutline
    {
        public const float Spacing = 1.0f;
        public const int MaxCount = 30;
        private const float CellSize = 0.5f;

        /// <summary>The points for a mask given as rows of '0' and '1'; empty when the mask has no occupied cell.</summary>
        public static (float X, float Z)[] FromMask(IReadOnlyList<string> rows)
        {
            var h = rows.Count;
            var w = 0;
            foreach (var r in rows) w = Math.Max(w, r.Length);
            bool Occupied(int row, int col) => row >= 0 && row < h && col >= 0 && col < rows[row].Length && rows[row][col] == '1';

            int startRow = -1, startCol = -1;
            for (var i = 0; i < h && startRow < 0; i++)
                for (var j = 0; j < w; j++)
                    if (Occupied(i, j)) { startRow = i; startCol = j; break; }
            var points = new List<(float, float)>();
            if (startRow < 0) return Array.Empty<(float, float)>();

            // corners are (column, row) grid vertices; the walk keeps occupied cells on its left (y grows to the south)
            int vx = startCol + 1, vy = startRow, dx = -1, dy = 0;
            int firstX = vx, firstY = vy, firstDx = dx, firstDy = dy;
            float carry = 0;
            var guard = 0;
            do
            {
                // walk one edge from (vx, vy) in (dx, dy): sample along its 0.5 units
                var len = CellSize;
                while (carry + len >= Spacing && points.Count < MaxCount)
                {
                    len -= Spacing - carry;
                    var back = CellSize - len;
                    points.Add(((vx + dx * back / CellSize - w / 2f) / 2f, (vy + dy * back / CellSize - h / 2f) / 2f));
                    carry = 0;
                }
                carry += len;
                vx += dx; vy += dy;
                // at the new corner: the cells ahead on the right and on the left of the heading decide the turn
                var (lx, ly) = (dy, -dx);
                var (rx, ry) = (-dy, dx);
                bool Ahead(int sx, int sy) => Occupied(sy > 0 ? vy : vy - 1, sx > 0 ? vx : vx - 1);
                if (Ahead(dx + rx, dy + ry)) { dx = rx; dy = ry; }
                else if (!Ahead(dx + lx, dy + ly)) { dx = lx; dy = ly; }
            } while ((vx != firstX || vy != firstY || dx != firstDx || dy != firstDy) && ++guard < 4 * (w + h + 4) * (w + h + 4));
            return points.ToArray();
        }
    }
}
