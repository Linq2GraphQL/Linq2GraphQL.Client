# Linq2GraphQL.Generator

A dotnet tool, run as `Linq2GraphQL`, that reads a GraphQL schema and writes a strongly typed C# client for it. The client depends on the `Linq2GraphQL.Client` package and lets you query the server with LINQ-style lambdas.

## Install

```
dotnet tool install Linq2GraphQL.Generator -g --prerelease
```

## Generate

From an endpoint:

```
Linq2GraphQL https://spacex-production.up.railway.app/ -c=SpaceXClient -n=SpaceX -o=Generated
```

Or from a schema file (SDL), with no server running:

```
Linq2GraphQL --schema schema.graphql -c=SpaceXClient -n=SpaceX -o=Generated
```

Then add the runtime to your project:

```
dotnet add package Linq2GraphQL.Client --prerelease
```

## Options

| Option | Description |
| --- | --- |
| `<endpoint>` | URL of the GraphQL service to introspect |
| `-sc`, `--schema` | SDL schema file to generate from instead of an endpoint |
| `-o`, `--output` | Output folder (default `Linq2GraphQL_Generated`) |
| `-n`, `--namespace` | Namespace of the generated classes |
| `-c`, `--client` | Name of the generated client class |
| `-t`, `--token` | Bearer token sent with the introspection query |
| `-s`, `--subscriptions` | Include subscriptions (needs `Linq2GraphQL.Client.Subscriptions`) |
| `-nu`, `--nullable` | Annotate the client for nullable reference types |
| `-es`, `--enum-strategy` | `AddUnknownOption` gives every enum an `Unknown` member |
| `-d`, `--deprecated` | Include deprecated fields and enum values as `[Obsolete]` |
| `-ag`, `--agent` | Agent mode (preview, needs `Linq2GraphQL.Client.AI`) |
| `-sa`, `--standalone` | Write a copy of the runtime into the output instead of using the package |
| `-jc`, `--json-context` | Generate a System.Text.Json source generated context |
| `-cf`, `--config` | JSON settings file (default `linq2graphql.json`) |

Every option can also be set in `linq2graphql.json`, which is picked up from the current directory, so regenerating is just `Linq2GraphQL`. The settings file can also map GraphQL scalars to your own types.

Next to the client, the generator writes `schema.graphql` and a `README.md` describing how to use it.

More: https://linq2graphql.com/generator
