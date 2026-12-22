#if NET11_0_OR_GREATER
using System.IO.Pipelines;
using System.Text;
using Esolang.Piet.Generator.CoverageProbe;
using Microsoft.Extensions.Logging;

namespace Esolang.Piet.Generator.Tests;

// Executes the methods generated into Generator.CoverageProbe so the
// emitted runtime (PietRuntime / PietPlusPlusRuntime) runs under the
// coverage collector. The CI coverage gate measures the generated
// file of the probe assembly separately from product code; these
// tests are what drives it.
//
// Note: the generated runtime writes out-number as a single byte
// (same as out-char), unlike the Processor, which writes decimal
// text. Expectations below follow the generated runtime.
public sealed class GeneratedCodeCoverageProbeTests
{
    sealed class ListLogger(Action? onLog = null) : ILogger
    {
        public List<string> Logs { get; } = [];
        public List<(LogLevel Level, EventId EventId)> LogMetadata { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Logs.Add(formatter(state, exception));
            LogMetadata.Add((logLevel, eventId));
            onLog?.Invoke();
        }
    }

    sealed class CancelOnWriteWriter(CancellationTokenSource source) : StringWriter
    {
        public override void Write(char value)
        {
            base.Write(value);
            source.Cancel();
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_SyncShapes(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        await Assert.That(PietProbe.RunSync()).IsEqualTo("AA");
        await Assert.That(PietProbe.RunSyncWithInput("10\nA")).IsEqualTo("K");

        var writer = new StringWriter();
        PietProbe.RunSyncToTextWriter(writer);
        await Assert.That(writer.ToString()).IsEqualTo("\u000e\u0003\0\0");

        var logger = new ListLogger();
        var logWriter = new StringWriter();
        PietProbe.RunSyncWithLogger(logWriter, logger);
        await Assert.That(logWriter.ToString()).IsEqualTo("\u0002\u0001\u0003");
        await Assert.That(logger.Logs).IsNotEmpty();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_AsyncShapes(CancellationToken cancellationToken)
    {
        await Assert.That(await PietProbe.RunAsync(cancellationToken)).IsEqualTo("AA");
        await Assert.That(await PietProbe.RunValueTaskAsync("10\nA", cancellationToken)).IsEqualTo("K");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_EnumerableShapes(CancellationToken cancellationToken)
    {
        var bytes = PietProbe.RunEnumerable().ToArray();
        await Assert.That(Encoding.UTF8.GetString(bytes)).IsEqualTo("AA");

        var asyncBytes = new List<byte>();
        await foreach (var b in PietProbe.RunAsyncEnumerable("10\nA", cancellationToken))
            asyncBytes.Add(b);
        await Assert.That(Encoding.UTF8.GetString([.. asyncBytes])).IsEqualTo("K");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_ReaderWriterShapes(CancellationToken cancellationToken)
    {
        await Assert.That(PietProbe.RunWithTextReader(new StringReader("10\nA"))).IsEqualTo("K");

        var inputPipe = new Pipe();
        await inputPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), cancellationToken);
        await inputPipe.Writer.CompleteAsync();
        await Assert.That(PietProbe.RunWithPipeReader(inputPipe.Reader)).IsEqualTo("K");

        var outputPipe = new Pipe();
        PietProbe.RunWithPipeWriter(outputPipe.Writer);
        await outputPipe.Writer.CompleteAsync();
        var result = await new StreamReader(outputPipe.Reader.AsStream()).ReadToEndAsync(cancellationToken);
        await Assert.That(result).IsEqualTo("AA");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlusProbe_AllShapes(CancellationToken cancellationToken)
    {
        await Assert.That(PietPlusPlusProbe.RunSync()).IsEqualTo("AA");
        await Assert.That(PietPlusPlusProbe.RunSyncWithInput("10\nA")).IsEqualTo("K");
        await Assert.That(await PietPlusPlusProbe.RunAsync(cancellationToken)).IsEqualTo("AA");
        await Assert.That(await PietPlusPlusProbe.RunValueTaskAsync("10\nA", cancellationToken)).IsEqualTo("K");

        var bytes = PietPlusPlusProbe.RunEnumerable().ToArray();
        await Assert.That(Encoding.UTF8.GetString(bytes)).IsEqualTo("AA");

        var asyncBytes = new List<byte>();
        await foreach (var b in PietPlusPlusProbe.RunAsyncEnumerable("10\nA", cancellationToken))
            asyncBytes.Add(b);
        await Assert.That(Encoding.UTF8.GetString([.. asyncBytes])).IsEqualTo("K");

        var writer = new StringWriter();
        var plusPlusLogger = new ListLogger();
        PietPlusPlusProbe.RunSyncWithLogger(writer, plusPlusLogger);
        await Assert.That(writer.ToString()).IsEqualTo("AA");
        await Assert.That(plusPlusLogger.Logs).IsNotEmpty();
        await Assert.That(plusPlusLogger.Logs)
            .Contains(static log => log.Contains("Piet++"));
        await Assert.That(plusPlusLogger.LogMetadata)
            .Contains(static metadata =>
                metadata.Level == LogLevel.Trace && metadata.EventId.Id == 1);
    }

    // Piet++ cancellation and logging mirror the Piet runtime: every
    // loop iteration checks the token and throws
    // OperationCanceledException (previously the Piet++ loops stopped
    // silently and returned partial output as if the program had
    // terminated), and a detected logger receives a Trace log per
    // color-transition command (previously the logger was accepted
    // and ignored).
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlusProbe_CancellationAndLogging(CancellationToken cancellationToken)
    {
        using var canceledSource = new CancellationTokenSource();
        await canceledSource.CancelAsync();
        var canceled = canceledSource.Token;

        await Assert.That(() => PietPlusPlusProbe.RunSyncWithCancellation(canceled))
            .Throws<OperationCanceledException>();
        await Assert.That(() => PietPlusPlusProbe.RunEnumerableWithCancellation(canceled).ToArray())
            .Throws<OperationCanceledException>();
        await Assert.That(async () => await PietPlusPlusProbe.RunAsync(canceled))
            .Throws<OperationCanceledException>();
        await Assert.That(async () =>
            {
                await foreach (var b in PietPlusPlusProbe.RunAsyncEnumerable("10\nA", canceled))
                    _ = b;
            })
            .Throws<OperationCanceledException>();

        var asyncLogger = new ListLogger();
        await Assert.That(await PietPlusPlusProbe.RunAsyncWithLogger(asyncLogger, cancellationToken))
            .IsEqualTo("AA");
        await Assert.That(asyncLogger.Logs).IsNotEmpty();

        var enumerableLogger = new ListLogger();
        await Assert.That(Encoding.UTF8.GetString(
                [.. PietPlusPlusProbe.RunEnumerableWithLogger(enumerableLogger)]))
            .IsEqualTo("AA");
        await Assert.That(enumerableLogger.Logs).IsNotEmpty();

        var asyncEnumerableLogger = new ListLogger();
        var asyncBytes = new List<byte>();
        await foreach (var b in PietPlusPlusProbe.RunAsyncEnumerableWithLogger(
            asyncEnumerableLogger, cancellationToken))
            asyncBytes.Add(b);
        await Assert.That(Encoding.UTF8.GetString([.. asyncBytes])).IsEqualTo("AA");
        await Assert.That(asyncEnumerableLogger.Logs).IsNotEmpty();

        // Cancelling mid-execution (here from the first log call)
        // throws instead of returning the partial output as a normal
        // result; output already written to the writer stays written.
        using var midSource = new CancellationTokenSource();
        var midWriter = new CancelOnWriteWriter(midSource);
        var midLogger = new ListLogger();
        await Assert.That(() => PietPlusPlusProbe.RunSyncWithLoggerAndCancellation(
                midWriter, midLogger, midSource.Token))
            .Throws<OperationCanceledException>();
        await Assert.That(midLogger.Logs).IsNotEmpty();
        // Output written before cancellation stays written.
        await Assert.That(midWriter.ToString()).IsEqualTo("A");

        using var asyncMidSource = new CancellationTokenSource();
        var asyncMidLogger = new ListLogger(() => asyncMidSource.Cancel());
        await Assert.That(async () => await PietPlusPlusProbe.RunAsyncWithLogger(
                asyncMidLogger, asyncMidSource.Token))
            .Throws<OperationCanceledException>();

        // Async-enumerable: bytes already yielded stay observed, then
        // the next iteration throws instead of completing normally.
        using var streamSource = new CancellationTokenSource();
        var streamLogger = new ListLogger();
        var streamBytes = new List<byte>();
        await Assert.That(async () =>
            {
                await foreach (var b in PietPlusPlusProbe.RunAsyncEnumerableWithLogger(
                    streamLogger, streamSource.Token))
                {
                    streamBytes.Add(b);
                    streamSource.Cancel();
                }
            })
            .Throws<OperationCanceledException>();
        await Assert.That(Encoding.UTF8.GetString([.. streamBytes])).IsEqualTo("A");

        // Buffered enumerable cancelled mid-run throws instead of
        // returning the partial bytes.
        using var bufferedSource = new CancellationTokenSource();
        var bufferedLogger = new ListLogger(() => bufferedSource.Cancel());
        await Assert.That(() => PietPlusPlusProbe
                .RunEnumerableWithLoggerAndCancellation(bufferedLogger, bufferedSource.Token)
                .ToArray())
            .Throws<OperationCanceledException>();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_ArithmeticAndRollShapes(CancellationToken cancellationToken)
    {
        await Assert.That(await PietProbe.RunArithmeticAsync(cancellationToken))
            .IsEqualTo("\u000e\u0003\0\0");
        await Assert.That(Encoding.UTF8.GetString([.. PietProbe.RunArithmeticEnumerable()]))
            .IsEqualTo("\u000e\u0003\0\0");

        var rollBytes = new List<byte>();
        await foreach (var b in PietProbe.RunRollAsyncEnumerable(cancellationToken))
            rollBytes.Add(b);
        byte[] expectedRoll = [2, 1, 3];
        await Assert.That(rollBytes.ToArray()).IsEquivalentTo(expectedRoll);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_AllCommandsShapes(CancellationToken cancellationToken)
    {
        byte[] expected =
        [
            9, 3, 18, 3, 1,       // arithmetic
            0, 8, 0, 8,           // divide/mod by zero
            1, 0, 1, 0,           // not / greater
            7, 7, 7, 2, 1, 3,    // dup / pop / roll
            (byte)'A', (byte)'B', (byte)'C', // pointer / switch
            42, (byte)'Z',        // input
        ];
        var expectedString = Encoding.UTF8.GetString(expected);
        await Assert.That(PietProbe.RunAllCommands("42\nZ")).IsEqualTo(expectedString);
        await Assert.That(await PietProbe.RunAllCommandsAsync("42\nZ", cancellationToken))
            .IsEqualTo(expectedString);
        await Assert.That(PietProbe.RunAllCommandsEnumerable("42\nZ").ToArray())
            .IsEquivalentTo(expected);

        var asyncBytes = new List<byte>();
        await foreach (var b in PietProbe.RunAllCommandsAsyncEnumerable("42\nZ", cancellationToken))
            asyncBytes.Add(b);
        await Assert.That(asyncBytes.ToArray()).IsEquivalentTo(expected);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlusProbe_AllCommandsShapes(CancellationToken cancellationToken)
    {
        // Out-int writes a single byte in the generated runtime.
        byte[] expected =
        [
            9, 3, 18, 3, 1, 251, 1, 0, 1, 1, 1, // arithmetic (-5 as byte)
            0, 8, 0, 8,                          // divide/mod by zero
            7, 7, 7, 2, 1, 3,                    // stack / roll
            0, 1, 7, 1, 9, 7,                    // nested stacks
            (byte)'A', (byte)'B', (byte)'C',      // pointer / toggle
            42, (byte)'Z',                        // input
        ];
        // String-returning shapes decode the output bytes as UTF-8,
        // so the -5 byte becomes the replacement character there.
        var expectedString = Encoding.UTF8.GetString(expected);
        await Assert.That(PietPlusPlusProbe.RunAllCommands("42\nZ")).IsEqualTo(expectedString);
        await Assert.That(await PietPlusPlusProbe.RunAllCommandsAsync("42\nZ", cancellationToken))
            .IsEqualTo(expectedString);
        await Assert.That(PietPlusPlusProbe.RunAllCommandsEnumerable("42\nZ").ToArray())
            .IsEquivalentTo(expected);

        var asyncBytes = new List<byte>();
        await foreach (var b in PietPlusPlusProbe.RunAllCommandsAsyncEnumerable("42\nZ", cancellationToken))
            asyncBytes.Add(b);
        await Assert.That(asyncBytes.ToArray()).IsEquivalentTo(expected);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Probe_WhiteSlideShapes(CancellationToken cancellationToken)
    {
        await Assert.That(PietProbe.RunWhiteSlide()).IsEqualTo("");
        await Assert.That(await PietProbe.RunWhiteSlideAsync(cancellationToken)).IsEqualTo("");
        await Assert.That(PietProbe.RunWhiteSlideEnumerable().ToArray()).IsEmpty();
        var pietBytes = new List<byte>();
        await foreach (var b in PietProbe.RunWhiteSlideAsyncEnumerable(cancellationToken))
            pietBytes.Add(b);
        await Assert.That(pietBytes).IsEmpty();

        await Assert.That(PietPlusPlusProbe.RunWhiteSlide()).IsEqualTo("");
        await Assert.That(await PietPlusPlusProbe.RunWhiteSlideAsync(cancellationToken)).IsEqualTo("");
        await Assert.That(PietPlusPlusProbe.RunWhiteSlideEnumerable().ToArray()).IsEmpty();
        var plusPlusBytes = new List<byte>();
        await foreach (var b in PietPlusPlusProbe.RunWhiteSlideAsyncEnumerable(cancellationToken))
            plusPlusBytes.Add(b);
        await Assert.That(plusPlusBytes).IsEmpty();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Probe_InputWithoutInterfaceThrows(CancellationToken cancellationToken)
    {
        await Assert.That(() => PietProbe.RunInputWithoutInterface())
            .Throws<InvalidOperationException>();
        await Assert.That(async () => await PietProbe.RunInputWithoutInterfaceAsync(cancellationToken))
            .Throws<InvalidOperationException>();
        await Assert.That(() => PietPlusPlusProbe.RunInputWithoutInterface())
            .Throws<InvalidOperationException>();
        await Assert.That(async () => await PietPlusPlusProbe.RunInputWithoutInterfaceAsync())
            .Throws<InvalidOperationException>();
        await Assert.That(() => PietProbe.RunOutputWithoutInterface())
            .Throws<InvalidOperationException>();
        await Assert.That(() => PietPlusPlusProbe.RunOutputWithoutInterface())
            .Throws<InvalidOperationException>();
        await Assert.That(PietProbe.RunWhiteSlideBlocked()).IsEqualTo("");
        await Assert.That(PietPlusPlusProbe.RunWhiteSlideBlocked()).IsEqualTo("");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_PipeReaderEmptyAndPartial(CancellationToken cancellationToken)
    {
        var emptyPipe = new Pipe();
        await emptyPipe.Writer.CompleteAsync();
        await Assert.That(PietProbe.RunWithPipeReader(emptyPipe.Reader)).IsEqualTo("");

        // Number arrives without a newline and the pipe stays open:
        // the reader must wait for more data instead of consuming a
        // partial line, then finish when the rest arrives.
        var partialPipe = new Pipe();
        await partialPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10"), cancellationToken);
        var run = PietProbe.RunWithPipeReaderAsync(partialPipe.Reader, cancellationToken);
        await Task.Delay(50, cancellationToken);
        await Assert.That(run.IsCompleted).IsFalse();
        await partialPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("\nA"), cancellationToken);
        await partialPipe.Writer.CompleteAsync();
        await Assert.That(await run).IsEqualTo("K");

        // Two numbers on separate lines are consumed one line at a
        // time, not as one buffer-wide parse.
        var twoNumbersPipe = new Pipe();
        await twoNumbersPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\n32\n"), cancellationToken);
        await twoNumbersPipe.Writer.CompleteAsync();
        await Assert.That(PietProbe.RunTwoNumbers(twoNumbersPipe.Reader)).IsEqualTo("*");

        // Final number without a trailing newline, and an invalid
        // line (parses as no input, so nothing is pushed).
        var noNewlinePipe = new Pipe();
        await noNewlinePipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\n32"), cancellationToken);
        await noNewlinePipe.Writer.CompleteAsync();
        await Assert.That(PietProbe.RunTwoNumbers(noNewlinePipe.Reader)).IsEqualTo("*");

        var invalidPipe = new Pipe();
        await invalidPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("abc\n32\n"), cancellationToken);
        await invalidPipe.Writer.CompleteAsync();
        // First number missing: add has one operand, dup/out emit 32.
        await Assert.That(PietProbe.RunTwoNumbers(invalidPipe.Reader)).IsEqualTo(" ");

        var emptyAsyncPipe = new Pipe();
        await emptyAsyncPipe.Writer.CompleteAsync();
        await Assert.That(await PietProbe.RunWithPipeReaderAsync(emptyAsyncPipe.Reader, cancellationToken))
            .IsEqualTo("");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietProbe_PipeReaderCanceledEmptyAndPartialSync(CancellationToken cancellationToken)
    {
        // A canceled pending read returns no number; the buffered
        // bytes remain for the following char read ('1' = 49, dup/out).
        var canceledPipe = new Pipe();
        await canceledPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), cancellationToken);
        await canceledPipe.Writer.CompleteAsync();
        canceledPipe.Reader.CancelPendingRead();
        await Assert.That(PietProbe.RunWithPipeReader(canceledPipe.Reader)).IsEqualTo("1");

        var canceledTwoNumbersPipe = new Pipe();
        await canceledTwoNumbersPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\n32\n"), cancellationToken);
        await canceledTwoNumbersPipe.Writer.CompleteAsync();
        canceledTwoNumbersPipe.Reader.CancelPendingRead();
        await Assert.That(PietProbe.RunTwoNumbers(canceledTwoNumbersPipe.Reader)).IsEqualTo("\n");

        // Empty but not completed: the sync reader waits for data.
        var emptyPipe = new Pipe();
        var emptyRun = Task.Run(() => PietProbe.RunTwoNumbers(emptyPipe.Reader), cancellationToken);
        await Task.Delay(50, cancellationToken);
        await Assert.That(emptyRun.IsCompleted).IsFalse();
        await emptyPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\n32\n"), cancellationToken);
        await emptyPipe.Writer.CompleteAsync();
        await Assert.That(await emptyRun).IsEqualTo("*");

        // Partial line without newline: the sync reader waits for the
        // rest of the line instead of consuming it early.
        var partialPipe = new Pipe();
        await partialPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10"), cancellationToken);
        var partialRun = Task.Run(() => PietProbe.RunTwoNumbers(partialPipe.Reader), cancellationToken);
        await Task.Delay(50, cancellationToken);
        await Assert.That(partialRun.IsCompleted).IsFalse();
        await partialPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("\n32\n"), cancellationToken);
        await partialPipe.Writer.CompleteAsync();
        await Assert.That(await partialRun).IsEqualTo("*");

        // Async: canceled pending read, then empty-but-open pipe.
        var canceledAsyncPipe = new Pipe();
        await canceledAsyncPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), cancellationToken);
        await canceledAsyncPipe.Writer.CompleteAsync();
        canceledAsyncPipe.Reader.CancelPendingRead();
        await Assert.That(await PietProbe.RunWithPipeReaderAsync(canceledAsyncPipe.Reader, cancellationToken))
            .IsEqualTo("1");

        var emptyAsyncPipe = new Pipe();
        var emptyAsyncRun = PietProbe.RunWithPipeReaderAsync(emptyAsyncPipe.Reader, cancellationToken);
        await Task.Delay(50, cancellationToken);
        await Assert.That(emptyAsyncRun.IsCompleted).IsFalse();
        await emptyAsyncPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), cancellationToken);
        await emptyAsyncPipe.Writer.CompleteAsync();
        await Assert.That(await emptyAsyncRun).IsEqualTo("K");

        // Sync RunWithPipeReader: empty flush first, then a partial
        // line, then the rest. The reader must wait through both.
        var syncWaitPipe = new Pipe();
        var syncWaitRun = Task.Run(() => PietProbe.RunWithPipeReader(syncWaitPipe.Reader), cancellationToken);
        await syncWaitPipe.Writer.FlushAsync(cancellationToken);
        await Task.Delay(50, cancellationToken);
        await syncWaitPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10"), cancellationToken);
        await Task.Delay(50, cancellationToken);
        await Assert.That(syncWaitRun.IsCompleted).IsFalse();
        await syncWaitPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("\nA"), cancellationToken);
        await syncWaitPipe.Writer.CompleteAsync();
        await Assert.That(await syncWaitRun).IsEqualTo("K");

        // Async empty flush before data arrives.
        var asyncFlushPipe = new Pipe();
        var asyncFlushRun = PietProbe.RunWithPipeReaderAsync(asyncFlushPipe.Reader, cancellationToken);
        await asyncFlushPipe.Writer.FlushAsync(cancellationToken);
        await Task.Delay(50, cancellationToken);
        await asyncFlushPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), cancellationToken);
        await asyncFlushPipe.Writer.CompleteAsync();
        await Assert.That(await asyncFlushRun).IsEqualTo("K");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Probe_InputAtEof(CancellationToken cancellationToken)
    {
        // Input commands at EOF push nothing; the add/dup/out chain
        // then has too few operands and produces no output.
        await Assert.That(PietProbe.RunSyncWithInput("")).IsEqualTo("");
        await Assert.That(PietPlusPlusProbe.RunSyncWithInput("")).IsEqualTo("");
        await Assert.That(await PietProbe.RunValueTaskAsync("", cancellationToken)).IsEqualTo("");
    }
}
#endif
