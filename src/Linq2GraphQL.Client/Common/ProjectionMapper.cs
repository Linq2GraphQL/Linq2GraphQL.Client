using System.Diagnostics;
using System.Linq.Expressions;

namespace Linq2GraphQL.Client.Common;

/// <summary>
///     Runs a Select projection interpreted until the time spent in it would have paid for compiling it, then
///     compiled. Compiling and the first call of the compiled delegate cost about 0.5 ms, interpreting a projection
///     about 10 µs, and most queries run once (see LambdaBenchmarks and MapperRunBenchmarks).
/// </summary>
internal sealed class ProjectionMapper<T, TResult>(Expression<Func<T, TResult>> projection)
{
    private static readonly long CompileCost = Stopwatch.Frequency / 2000;

    private Func<T, TResult> interpreted;
    private Func<T, TResult> compiled;
    private long interpretedTime;

    internal bool IsCompiled => compiled != null;

    public TResult Invoke(T value)
    {
        if (compiled is { } compiledProjection)
        {
            return compiledProjection(value);
        }

        var interpretedProjection = interpreted ??= projection.Compile(preferInterpretation: true);
        var start = Stopwatch.GetTimestamp();
        var result = interpretedProjection(value);

        if (Interlocked.Add(ref interpretedTime, Stopwatch.GetTimestamp() - start) >= CompileCost)
        {
            compiled = projection.Compile();
        }

        return result;
    }
}
