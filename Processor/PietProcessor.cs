using Esolang.Piet.Parser;

namespace Esolang.Piet.Processor;

/// <summary>
/// Executes parsed Piet programs.
/// </summary>
public sealed partial class PietProcessor
{
    readonly PietContext context;

    /// <summary>
    /// Initializes the processor to execute the given context, which
    /// carries the program, language variant, step limit, and (after a
    /// run) the executed step count.
    /// </summary>
    /// <param name="context">The execution context.</param>
    public PietProcessor(PietContext context) => this.context = context;

    /// <summary>
    /// Initializes the processor with a parsed Piet program and no step
    /// limit. Equivalent to executing a fresh
    /// <see cref="PietContext"/>; use <see cref="Context"/> to read the
    /// executed step count afterwards.
    /// </summary>
    /// <param name="program">The parsed Piet program.</param>
    /// <param name="language">The language variant to execute.</param>
    /// <remarks>
    /// Note: <c>new PietProcessor(program, default)</c> is ambiguous
    /// between this constructor and the <see cref="PietContext"/>
    /// constructor (CS0121), because <c>default</c> converts to both
    /// <see cref="LanguageType"/> and <see cref="PietContext"/>; pass
    /// <see cref="LanguageType.Piet"/> explicitly. A <see langword="null"/>
    /// literal binds to the context constructor only.
    /// </remarks>
    public PietProcessor(PietProgram program, LanguageType language = LanguageType.Piet)
        : this(new PietContext(program, language))
    {
    }

    /// <summary>
    /// The execution context this processor runs, including the step
    /// limit and, after a run, the executed step count
    /// (<see cref="PietContext.Steps"/>).
    /// </summary>
    public PietContext Context => context;

    // Checks the step limit before a step's command executes, throwing
    // when the limit would be exceeded so the exceeding step produces
    // no output. The step itself is counted in PietContext.Steps only
    // when it completes (PietContext.UpdateBoundary), so a step still
    // in progress is never counted and Steps always agrees with the
    // recorded boundary state.
    internal static void CheckStepLimit(PietContext context)
    {
        if (context.MaxSteps is { } maxSteps && context.Steps >= maxSteps)
            throw new PietStepLimitException(maxSteps);
    }

    // Command names by command index (hue difference * 3 + lightness
    // difference), as reported in PietStepInfo.Command.
    internal static readonly string[] CommandNames =
    [
        "noop", "push", "pop", "add", "subtract", "multiply",
        "divide", "mod", "not", "greater", "pointer", "switch",
        "duplicate", "roll", "in-number", "in-char", "out-number",
        "out-char",
    ];

    static readonly int[] HueTable =
    [
        -1, -1,
        0, 0, 0,
        1, 1, 1,
        2, 2, 2,
        3, 3, 3,
        4, 4, 4,
        5, 5, 5,
    ];

    static readonly int[] LightnessTable =
    [
        -1, -1,
        0, 1, 2,
        0, 1, 2,
        0, 1, 2,
        0, 1, 2,
        0, 1, 2,
        0, 1, 2,
    ];

    static void ExecuteCommand(int hDiff, int lDiff, int blockSize,
        List<int> stack, ref int dp, ref int cc)
    {
        switch (hDiff * 3 + lDiff)
        {
            case 0:
                break;
            case 1:
                stack.Add(blockSize);
                break;
            case 2:
                if (stack.Count >= 1)
                    stack.RemoveAt(stack.Count - 1);
                break;
            case 3:
                if (stack.Count >= 2)
                {
                    var a = Pop(stack);
                    var b = Pop(stack);
                    stack.Add(b + a);
                }
                break;
            case 4:
                if (stack.Count >= 2)
                {
                    var a = Pop(stack);
                    var b = Pop(stack);
                    stack.Add(b - a);
                }
                break;
            case 5:
                if (stack.Count >= 2)
                {
                    var a = Pop(stack);
                    var b = Pop(stack);
                    stack.Add(b * a);
                }
                break;
            case 6:
                if (stack.Count >= 2 && stack[^1] != 0)
                {
                    // Compute before mutating: int.MinValue / -1 throws,
                    // and the stack must stay at the step boundary.
                    var result = stack[^2] / stack[^1];
                    Pop(stack);
                    Pop(stack);
                    stack.Add(result);
                }
                break;
            case 7:
                if (stack.Count >= 2 && stack[^1] != 0)
                {
                    var a = stack[^1];
                    var result = (stack[^2] % a + a) % a;
                    Pop(stack);
                    Pop(stack);
                    stack.Add(result);
                }
                break;
            case 8:
                if (stack.Count >= 1)
                {
                    var a = Pop(stack);
                    stack.Add(a == 0 ? 1 : 0);
                }
                break;
            case 9:
                if (stack.Count >= 2)
                {
                    var a = Pop(stack);
                    var b = Pop(stack);
                    stack.Add(b > a ? 1 : 0);
                }
                break;
            case 10:
                if (stack.Count >= 1)
                {
                    var a = Pop(stack);
                    dp = ((dp + a) % 4 + 4) % 4;
                }
                break;
            case 11:
                if (stack.Count >= 1)
                {
                    var a = Pop(stack);
                    if (a % 2 != 0)
                        cc ^= 1;
                }
                break;
            case 12:
                if (stack.Count >= 1)
                    stack.Add(stack[^1]);
                break;
            case 13:
                if (stack.Count >= 2)
                {
                    var rolls = Pop(stack);
                    var depth = Pop(stack);
                    if (depth > 0 && depth <= stack.Count)
                        Roll(stack, depth, rolls);
                }
                break;
            case 14:
            case 15:
            case 16:
            case 17:
                // Handled in IEventProcessor
                break;
        }
    }

    internal static void ApplyRetry(int attempt, ref int dp, ref int cc)
    {
        if (attempt % 2 == 0)
            cc ^= 1;
        else
            dp = (dp + 1) & 3;
    }

    static bool SlideWhite(IReadOnlyList<PietColor> codels, int width, int height,
        ref int x, ref int y, int dp)
    {
        var visited = new HashSet<int>();

        while (true)
        {
            var idx = y * width + x;
            if (!visited.Add(idx))
                return false;

            if ((byte)codels[idx] != (byte)PietColor.White)
                return true;

            var nx = x + DpDx(dp);
            var ny = y + DpDy(dp);
            if (nx < 0 || nx >= width || ny < 0 || ny >= height
                || (byte)codels[ny * width + nx] == (byte)PietColor.Black)
                return false;

            x = nx;
            y = ny;
        }
    }

    static int Pop(List<int> stack)
    {
        var index = stack.Count - 1;
        var value = stack[index];
        stack.RemoveAt(index);
        return value;
    }

    static void Roll(List<int> stack, int depth, int rolls)
    {
        rolls = (rolls % depth + depth) % depth;
        for (var i = 0; i < rolls; i++)
        {
            var top = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            stack.Insert(stack.Count - depth + 1, top);
        }
    }

    internal static List<(int x, int y)> FloodFill(IReadOnlyList<PietColor> codels,
        int width, int height, int x, int y)
    {
        var color = codels[y * width + x];
        var visited = new bool[width * height];
        var result = new List<(int x, int y)>();
        var queue = new Queue<(int x, int y)>();

        visited[y * width + x] = true;
        queue.Enqueue((x, y));

        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            result.Add(cell);

            var cx = cell.x;
            var cy = cell.y;
            var nx = cx + 1;
            var ny = cy;
            EnqueueIfMatch(codels, width, height, color, nx, ny, visited, queue);

            nx = cx - 1;
            ny = cy;
            EnqueueIfMatch(codels, width, height, color, nx, ny, visited, queue);

            nx = cx;
            ny = cy + 1;
            EnqueueIfMatch(codels, width, height, color, nx, ny, visited, queue);

            nx = cx;
            ny = cy - 1;
            EnqueueIfMatch(codels, width, height, color, nx, ny, visited, queue);
        }

        return result;
    }

    static void EnqueueIfMatch(IReadOnlyList<PietColor> codels, int width, int height,
        PietColor color, int nx, int ny, bool[] visited, Queue<(int x, int y)> queue)
    {
        if (nx < 0 || nx >= width || ny < 0 || ny >= height)
            return;

        var idx = ny * width + nx;
        if (visited[idx] || codels[idx] != color)
            return;

        visited[idx] = true;
        queue.Enqueue((nx, ny));
    }

    internal static (int x, int y) FindEdge(List<(int x, int y)> block, int dp, int cc)
    {
        var bestX = block[0].x;
        var bestY = block[0].y;

        for (var i = 1; i < block.Count; i++)
        {
            var bx = block[i].x;
            var by = block[i].y;
            var better = dp switch
            {
                0 => bx > bestX || bx == bestX && (cc == 0 ? by < bestY : by > bestY),
                1 => by > bestY || by == bestY && (cc == 0 ? bx > bestX : bx < bestX),
                2 => bx < bestX || bx == bestX && (cc == 0 ? by > bestY : by < bestY),
                3 => by < bestY || by == bestY && (cc == 0 ? bx < bestX : bx > bestX),
                _ => throw new InvalidOperationException("Unexpected DP value"),
            };

            if (better)
            {
                bestX = bx;
                bestY = by;
            }
        }

        return (bestX, bestY);
    }

    internal static int DpDx(int dp) => dp switch { 0 => 1, 2 => -1, _ => 0 };

    internal static int DpDy(int dp) => dp switch { 1 => 1, 3 => -1, _ => 0 };
}
