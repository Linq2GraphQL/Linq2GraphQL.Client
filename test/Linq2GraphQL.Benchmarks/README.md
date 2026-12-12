# Linq2GraphQL.Benchmarks

BenchmarkDotNet benchmarks for the client runtime, run against the generated `Linq2GraphQL.TestClient`. Every
request goes to a canned HTTP handler, so the numbers measure the client and not a server or the network. All
benchmarks report allocations.

| Class | What it measures |
|---|---|
| `QueryBenchmarks` | Building a query from its lambdas (`Build`), and building it and writing the query text (`BuildAndRender`), for the shapes in `QueryShapes` |
| `LambdaBenchmarks` | The steps of one `Select` projection on their own: parse, null-safe rewrite, compile, compile and run |
| `MapperRunBenchmarks` | Running a projection mapper that is already built, compiled against interpreted |
| `ResponseBenchmarks` | Steady state: reading a response body (`Read`), and the whole request (`Execute`, and `ExecuteProjection`/`ExecuteRichProjection` with a small and a rich `Select`), for 1, 100 and 1000 customers |
| `FirstRequestBenchmarks` | The first request of an app: one call in a new process for each measurement, so JIT and JSON metadata are included |

Run all of them, or one class (always in Release):

```shell
dotnet run -c Release --project test/Linq2GraphQL.Benchmarks -- --filter '*'
dotnet run -c Release --project test/Linq2GraphQL.Benchmarks -- --filter '*QueryBenchmarks*'
```

Add `--job short` for a quick result with less precision, and `--job dry` to check that every benchmark runs.
Results go to `BenchmarkDotNet.Artifacts/` (ignored by git), as Markdown, CSV and HTML.

To compare a change, run the same filter on `main` and on the branch with a different `--artifacts` folder,
then compare the Markdown tables. CI only builds this project, it does not run it.
