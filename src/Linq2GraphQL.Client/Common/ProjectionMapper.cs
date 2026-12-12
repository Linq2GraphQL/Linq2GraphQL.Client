using System.Diagnostics;
using System.Linq.Expressions;

namespace Linq2GraphQL.Client.Common;

/// <summary>
///     Runs a Select projection interpreted until the time spent in it would have paid for compiling it, then
///     compiled. Compiling and the first call of the compiled delegate cost about 0.5 ms, interpreting a projection
///     about 10 µs, and most queries run once (see LambdaBenchmarks and MapperRunBenchmarks). One call cannot switch
///     midway, so a result read from a large response is mapped compiled from the start.
/// </summary>
internal sealed class ProjectionMapper<T, TResult>(Expression<Func<T, TResult>> projection)
{
    internal const long CompileAtResponseLength = 256 * 1024;
    private static readonly long CompileCost = Stopwatch.Frequency / 2000;

    private Func<T, TResult> interpreted;
    private Func<T, TResult> compiled;
    private long interpretedTime;
    private int compileStarted;

    internal bool IsCompiled => compiled != null;

    public TResult Invoke(T value) => Invoke(value, 0);

    /// <param name="value">The result to map.</param>
    /// <param name="responseLength">The length of the response the result was read from, or 0 when unknown.</param>
    public TResult Invoke(T value, long responseLength)
    {
        if ((compiled ?? (responseLength >= CompileAtResponseLength ? Compile() : null)) is { } compiledProjection)
        {
            return compiledProjection(value);
        }

        var interpretedProjection = interpreted ??= projection.Compile(preferInterpretation: true);
        var start = Stopwatch.GetTimestamp();
        var result = interpretedProjection(value);

        if (Interlocked.Add(ref interpretedTime, Stopwatch.GetTimestamp() - start) >= CompileCost)
        {
            Compile();
        }

        return result;
    }

    private Func<T, TResult> Compile()
    {
        if (Interlocked.Exchange(ref compileStarted, 1) == 0)
        {
            compiled = projection.Compile();
        }

        return compiled;
    }
}
