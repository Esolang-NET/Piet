using Esolang.Piet.Parser;

namespace Esolang.Piet.Processor;

// Reusable scratch space for counting flood fills of color blocks.
//
// The interpreter only ever needs two facts about the current block:
// its codel count (the push value / step info) and, for each of the
// eight direction-pointer / codel-chooser combinations, the edge
// codel a move leaves from. Materializing the block's cells as a
// list (plus a queue and a visited array) on every step allocated
// several arrays sized by the block; this scratch instead allocates
// two int arrays once per run and reuses them for every step, so a
// step's flood fill allocates nothing.
//
// Visited marks are generation stamps: each fill increments the
// generation and stamps the cells it visits with that value, so no
// clearing pass over the program is needed between fills. The queue
// holds cell indices and is sized for the whole program, which
// bounds any single block, so it never grows. The block extremes
// (and the coordinate range along each extreme) are tracked while
// filling, which is exactly the information the eight edge codels
// are selected from.
sealed class FloodFillScratch
{
    readonly int[] stamps;
    readonly int[] queue;
    int generation;

    // Extremes of the most recently filled block: for the leftmost
    // and rightmost columns, the topmost/bottommost codel in that
    // column, and likewise for the topmost and bottommost rows.
    int minX;
    int minXMinY;
    int minXMaxY;
    int maxX;
    int maxXMinY;
    int maxXMaxY;
    int minY;
    int minYMinX;
    int minYMaxX;
    int maxY;
    int maxYMinX;
    int maxYMaxX;

    internal FloodFillScratch(int width, int height)
    {
        // A degenerate program keeps the historical failure mode:
        // the caller still indexes the codels and throws there,
        // instead of this allocation throwing first.
        var cellCount = width > 0 && height > 0 ? width * height : 0;
        stamps = new int[cellCount];
        queue = new int[cellCount];
    }

    // Fills the block of same-colored codels containing (x, y),
    // records its extremes for Edge, and returns its codel count.
    internal int FloodFill(
        IReadOnlyList<PietColor> codels, int width, int height, int x, int y)
    {
        var color = codels[y * width + x];

        if (++generation == int.MaxValue)
        {
            // Stamping int.MaxValue would let the next fill wrap
            // onto stale stamps; clear once and restart the
            // generation count instead.
            Array.Clear(stamps);
            generation = 1;
        }

        minX = maxX = x;
        minXMinY = minXMaxY = maxXMinY = maxXMaxY = y;
        minY = maxY = y;
        minYMinX = minYMaxX = maxYMinX = maxYMaxX = x;

        var head = 0;
        var tail = 0;
        var count = 0;
        stamps[y * width + x] = generation;
        queue[tail++] = y * width + x;

        while (head < tail)
        {
            var index = queue[head++];
            count++;
            var cx = index % width;
            var cy = index / width;

            if (cx > maxX)
            {
                maxX = cx;
                maxXMinY = cy;
                maxXMaxY = cy;
            }
            else if (cx == maxX)
            {
                maxXMinY = Math.Min(maxXMinY, cy);
                maxXMaxY = Math.Max(maxXMaxY, cy);
            }

            if (cx < minX)
            {
                minX = cx;
                minXMinY = cy;
                minXMaxY = cy;
            }
            else if (cx == minX)
            {
                minXMinY = Math.Min(minXMinY, cy);
                minXMaxY = Math.Max(minXMaxY, cy);
            }

            if (cy > maxY)
            {
                maxY = cy;
                maxYMinX = cx;
                maxYMaxX = cx;
            }
            else if (cy == maxY)
            {
                maxYMinX = Math.Min(maxYMinX, cx);
                maxYMaxX = Math.Max(maxYMaxX, cx);
            }

            if (cy < minY)
            {
                minY = cy;
                minYMinX = cx;
                minYMaxX = cx;
            }
            else if (cy == minY)
            {
                minYMinX = Math.Min(minYMinX, cx);
                minYMaxX = Math.Max(minYMaxX, cx);
            }

            if (cx + 1 < width)
                EnqueueIfMatch(codels, index + 1, color, ref tail);
            if (cx > 0)
                EnqueueIfMatch(codels, index - 1, color, ref tail);
            if (cy + 1 < height)
                EnqueueIfMatch(codels, index + width, color, ref tail);
            if (cy > 0)
                EnqueueIfMatch(codels, index - width, color, ref tail);
        }

        return count;
    }

    void EnqueueIfMatch(
        IReadOnlyList<PietColor> codels, int index, PietColor color,
        ref int tail)
    {
        if (stamps[index] != generation && codels[index] == color)
        {
            stamps[index] = generation;
            queue[tail++] = index;
        }
    }

    // The edge codel of the most recently filled block for the given
    // direction pointer and codel chooser: the farthest codel in the
    // direction pointer's direction, breaking ties toward the codel
    // chooser's side. A codel chooser other than 0 selects the same
    // side as 1, as the historical list-based edge selection did.
    internal (int X, int Y) Edge(int dp, int cc) => (dp, cc) switch
    {
        (0, 0) => (maxX, maxXMinY),
        (0, _) => (maxX, maxXMaxY),
        (1, 0) => (maxYMaxX, maxY),
        (1, _) => (maxYMinX, maxY),
        (2, 0) => (minX, minXMaxY),
        (2, _) => (minX, minXMinY),
        (3, 0) => (minYMinX, minY),
        (3, _) => (minYMaxX, minY),
        _ => throw new InvalidOperationException("Unexpected DP value"),
    };
}
