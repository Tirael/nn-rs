# CA1063 ArchUnitNET architecture test

This repository contains a minimal .NET 10 solution that demonstrates an
architecture test for
[CA1063: Implement IDisposable correctly](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca1063)
with [ArchUnitNET](https://github.com/TNG/ArchUnitNET).

## Projects

- `src/Ca1063.Sample` - sample production assembly with an `IDisposable`
  implementation.
- `tests/Ca1063.ArchitectureTests` - xUnit architecture tests that load the
  sample assembly through `ArchLoader` and apply a custom ArchUnitNET condition.

## Run

```bash
dotnet test Ca1063.ArchUnitNet.sln -c Debug
```

ArchUnitNET analyzes compiled assemblies, so Debug configuration is preferred
for architecture tests.

## What the CA1063 test validates

For classes that own an `IDisposable` implementation, the test checks that:

- derived disposable types do not reimplement `IDisposable`;
- `Dispose()` is public, non-virtual, parameterless, and returns `void`;
- unsealed disposable types declare `protected virtual void Dispose(bool disposing)`;
- `Dispose()` calls `Dispose(true)` when the pattern requires `Dispose(bool)`;
- `Dispose()` calls `GC.SuppressFinalize(this)`;
- a declared finalizer calls `Dispose(false)`.
