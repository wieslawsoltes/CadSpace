# C# macros

`MACRO` (alias `MAC`, **Manage → Automation**, **Tools → C# Macros**) opens the macro editor. Macros are C# scripts (`.csx`) that are compiled with Roslyn at run time and executed against the active drawing.

```csharp
UseLayer("Grid", 0xFF4A9DE9);
for (var x = 0; x <= 100; x += 10)
{
    Line(P(x, 0), P(x, 100));
}

for (var y = 0; y <= 100; y += 10)
{
    Line(P(0, y), P(100, y));
}

Print($"{EntitiesOf<LineEntity>().Count()} lines");
```

## Using the editor

- **Run (F5)** compiles off the UI thread, then executes on the UI thread. **Check** compiles without running. **Stop** cancels a run; closing the dialog also cancels it.
- A run is one Undo step. A compile error, runtime exception, validation failure or cancellation restores the drawing and keeps the existing Undo/Redo history.
- Runtime errors name the macro line, for example `Line 3: InvalidOperationException: …`. Compile diagnostics show `(line,column)`.
- **Open…** and **Save…** read and write `.csx` files through the platform file pickers. The editor keeps the last source while the application runs.
- **Tab** inserts four spaces. **Example** restores the sample macro.

### Availability

Macros run in the **desktop** app only. The browser build does not ship the C# compiler, which keeps it trimmed. In the browser, the editor can open, edit and save `.csx` files but cannot run them.

## Example: variables and math

```csharp
// Parameters
double radius = 50;
int sides = 6;
double waveLength = 200;
double amplitude = 20;
int steps = 72;

UseLayer("Example", 0xFF4A9DE9);
var center = P(0, 0);

// Circle: area and circumference
Circle(center, radius);
double area = PI * Pow(radius, 2);
double circumference = 2 * PI * radius;
Print($"Circle: R = {radius}, area = {area:F2}, circumference = {circumference:F2}");

// Regular polygon inscribed in the circle
var vertices = new List<Vec3>();
for (int i = 0; i < sides; i++)
{
    vertices.Add(Polar(center, radius, 360.0 / sides * i));
}

Polyline(vertices, closed: true);
double side = 2 * radius * Sin(PI / sides);
Print($"Polygon: side = {side:F2}, perimeter = {side * sides:F2}");

// Sine wave to the right of the circle
var wave = new List<Vec3>();
for (int i = 0; i <= steps; i++)
{
    double x = waveLength * i / steps;
    wave.Add(P(radius * 2 + x, amplitude * Sin(2 * PI * x / waveLength)));
}

Polyline(wave);
Text(P(-radius, -radius - 20), $"S = {area:F1}", 8);
return Round(area, 2);
```

Interpolated strings (`$"{area:F2}"`) use the current system culture, so the decimal separator may be a comma. Use `FormattableString.Invariant($"{area:F2}")` for a period. `Print(number)` always uses the invariant culture.

## How it works

`CadSpace.Scripting` compiles user C# code at run time and executes it against an open drawing. It depends only on `CadSpace.Engine` and Roslyn (`Microsoft.CodeAnalysis.CSharp.Scripting`) and has no UI, so the desktop app, tests and console tools can all use it.

```text
source (.csx) ──► MacroRunner.Compile ──► diagnostics (errors? → stop)
                        │  (cache: the same text is not compiled twice)
                        ▼
              Document.BeginTransaction("Macro")
                        ▼
       execute with MacroContext members as globals
       (Line, Circle, Command, …) → CadSession / CadDocument
                        ▼
   success → Commit (one Undo step)    error / Stop → Rollback (drawing restored)
                        ▼
                   MacroResult
```

1. **Globals.** Roslyn compiles the script with a globals object of type `MacroContext`, so macro code calls `Line(...)` rather than `context.Line(...)`.
2. **Same rules as commands.** Every edit goes through `CadSession` and `CadDocument`. Geometry validation, locked-layer checks and the current layer, color and linetype apply exactly as they do for interactive commands.
3. **Atomicity.** The whole run is wrapped in one `CadTransaction`. Edits inside it do not create their own Undo steps; `Commit` creates exactly one.
4. **Cancellation.** Every API member checks the `CancellationToken` first. After **Stop** or closing the dialog, the next API call throws `OperationCanceledException` and the transaction rolls back.
5. **Threads.** Compilation can run on a background thread. Execution must run on the UI thread, because the macro edits the session that the UI is bound to.
6. **Trust.** There is no sandbox. A macro is ordinary .NET code that runs with the application's permissions.

### Components

| Type | Assembly | Role |
| --- | --- | --- |
| `MacroRunner` | CadSpace.Scripting | Compiles, caches and runs macros |
| `MacroContext` | CadSpace.Scripting | The API that macro code sees |
| `MacroResult` | CadSpace.Scripting | The outcome of a run |
| `MacroDiagnostic` | CadSpace.Scripting | One compiler error or warning |
| `CadTransaction` | CadSpace.Model | Groups edits into one Undo step, with rollback |
| `ICadMacroHost` | CadSpace.Controls | Boundary between the editor and the scripting engine |
| `CadMacroEditor` | CadSpace.Controls | The reusable editor control |
| `MacroHost` | CadSpace.App | Desktop implementation and file pickers |

## API reference

### MacroRunner

Compiles and runs macros and caches compilations.

The constructor `MacroRunner(string? baseDirectory = null)` configures `ScriptOptions`:

- references to the .NET runtime, LINQ, immutable collections and the CadSpace Geometry, Model, Engine and Scripting assemblies;
- the namespaces in `Imports`, including `using static System.Math` (`Sin`, `Sqrt`, `PI`, …);
- debug information under the virtual file name `macro.csx`, so runtime errors report line numbers;
- when `baseDirectory` is given, `#load` and `#r` directives resolve relative to it.

| Member | Description |
| --- | --- |
| `ScriptPath` | `"macro.csx"`, the virtual file name used in stack traces. |
| `MaximumCharacters` | Source size limit: 1,000,000 characters. |
| `Imports` | Namespaces available without `using`: `System`, `System.Linq`, `System.Text`, `System.Collections.Generic`, `System.Collections.Immutable`, `System.Threading.Tasks`, `CadSpace.Geometry`, `CadSpace.Model`, `CadSpace.Engine`, `CadSpace.Scripting`, `System.Math` (static). |
| `Options` | The configured Roslyn `ScriptOptions`. |
| `Compile(code, cancellationToken)` | Compiles without running and returns the diagnostics. Safe to call on a background thread. |
| `RunAsync(code, context, transactionName = "Macro")` | Compiles (or uses the cache), opens a transaction, runs, and returns a `MacroResult`. It never throws for macro failures. |
| `Describe(exception)` | Formats an exception as `Line 3: InvalidOperationException: …`, unwrapping `TargetInvocationException` and `AggregateException`. |

`RunAsync` also:

- cancels any active command in the `CommandEngine` before the run;
- subscribes to `Commands.Message` during the run, so command messages such as `Distance = 5` appear in the macro output;
- cancels a command that the macro left unfinished;
- converts compile errors, cancellation and any exception into a `MacroResult`.

**Cache.** The 16 most recent distinct sources are kept (first in, first out), so rerunning the same code skips compilation. Each compilation loads an in-memory assembly that cannot be unloaded. The cache limits recompilation but does not reclaim assemblies that were already loaded.

### MacroContext

The API available to macro code. Every public member can be called directly from a macro. Angles are in degrees.

The constructor `MacroContext(session, commands?, output?, cancellationToken)` creates a new `CommandEngine` when `commands` is null and rejects an engine that belongs to another session. `output` receives each printed line as it is produced.

**State**

| Member | Description |
| --- | --- |
| `Session` | The `CadSession`: selection, current layer, color and linetype, and drafting modes. |
| `Commands` | The `CommandEngine`, the same one the command line uses. |
| `Document` | The `CadDocument` and its Undo history. |
| `Drawing` | The current immutable drawing. It changes after every edit, so read it again after modifying. |
| `CancellationToken` | Signaled when the user presses **Stop** or closes the editor. |
| `Output` | All printed lines and command messages, in order. |

**Output and cancellation**

| Member | Description |
| --- | --- |
| `Print(value)` | Writes a line. Numbers use the invariant culture. |
| `ThrowIfCancelled()` | Stops the macro if cancellation was requested. Call it in long loops that use no other API members. |

**Coordinates and queries**

| Member | Description |
| --- | --- |
| `P(x, y, z = 0)` | Creates a `Vec3` point. |
| `Polar(origin, distance, degrees)` | The point at a distance and XY angle from an origin. |
| `Entities` | Visible entities of the active layout, in drawing order. |
| `EntitiesOf<T>()` | Visible entities of one type, for example `EntitiesOf<CircleEntity>()`. |
| `Selection` | The selected entities. |
| `Find(id)` | Finds an entity by `Guid`, or returns null. |
| `Layers` | The layer names. |

**Selection**

| Member | Description |
| --- | --- |
| `Select(entities, mode)`, `Select(params entities)` | Changes the selection. Modes: `Replace`, `Add`, `Remove`, `Toggle`. Hidden entities are ignored. |
| `SelectAll()` | Selects every visible entity of the active layout. |
| `ClearSelection()` | Clears the selection. |

**Creating geometry**

Each member returns the *stored* entity, which already carries the current layer and properties.

| Member | Creates |
| --- | --- |
| `Add<T>(entity)`, `AddRange(entities)` | Arbitrary `Entity` records; `AddRange` adds them as one edit. |
| `Line(start, end)`, `Point(position)`, `Circle(center, radius)` | A line, point or circle. |
| `Arc(center, radius, startDegrees, endDegrees)` | A counterclockwise arc. |
| `Ellipse(center, majorAxis, ratio)` | An ellipse; `ratio` is minor/major. |
| `Polyline(points, closed)`, `Polyline(params points)` | A polyline with the current polyline width. |
| `Rectangle(corner, opposite)` | A closed rectangular polyline. |
| `Text(position, text, height = 12, rotationDegrees = 0)` | Single-line text. |
| `Insert(block, position, scale = 1, rotationDegrees = 0)` | A reference to an existing block. |

**Modifying**

Before every change, each entity must exist, must not be on a locked layer and must not be an opaque DXF record.

| Member | Description |
| --- | --- |
| `Replace(params updated)` | Replaces entities by Id, for example `Replace(circle with { Radius = 5 })`. |
| `Erase(entities)`, `Erase(params entities)` | Erases entities. |
| `Transform(entities, transform)` | Applies any `Transform3`. |
| `Move(entities, delta)` | Moves by a displacement. |
| `Rotate(entities, basePoint, degrees)` | Rotates in the XY plane. |
| `Scale(entities, basePoint, factor)` | Scales uniformly; the factor must be positive. |
| `Copy(entities, transform?)` | Copies with new Ids and returns the copies. |
| `Edit(drawing => …)` | Any whole-drawing edit, with full validation. |

**Layers and commands**

| Member | Description |
| --- | --- |
| `UseLayer(name, argb?)` | Creates the layer if needed, optionally sets its color, and makes it current. |
| `Command(name, params inputs)` | Runs a command as if typed on the command line. Inputs are `Vec3` points (like a click), numbers, or strings (`"10,20"`, `"@5<30"`, keywords, `""` for Enter). Throws `InvalidOperationException` if the command ends before all inputs are used. |

### MacroResult

An immutable record describing a run.

| Property | Description |
| --- | --- |
| `Success` | The macro completed and its edits were committed. |
| `Cancelled` | The run was stopped and the drawing restored. |
| `ReturnValue` | The value of the macro's `return` statement. |
| `Error` | The runtime error, with the macro line when known. |
| `Diagnostics` | Compiler errors and warnings. |
| `Elapsed` | Time spent compiling and running. |
| `Summary` | User-facing text: `Macro completed in … ms`, `Macro failed; …` or `Macro cancelled; …`. |

### MacroDiagnostic

`record MacroDiagnostic(Severity, Line, Column, Id, Message)` describes one compiler message. `IsError` is true for errors that prevent the run. `ToString()` returns text such as `(2,9) error CS0103: The name 'x' does not exist in the current context`. The custom code `CAD0001` means the source exceeds `MaximumCharacters`.

### CadTransaction

`CadDocument.BeginTransaction(name)` returns a `CadTransaction`:

| Member | Description |
| --- | --- |
| `Commit()` | Publishes all edits since the start as one Undo step. An empty transaction leaves history untouched. |
| `Rollback()` | Restores the starting drawing without creating an Undo step or clearing Redo. |
| `Dispose()` | Rolls back unless already committed. |
| `Name`, `Start`, `IsCompleted` | The Undo step name, the starting drawing and the completion state. |

`CadDocument.InTransaction` reports whether one is open. Transactions do not nest. `Undo`, `Redo` and `Load` throw `InvalidOperationException` while a transaction is open.

### Application integration

`CadSpace.Controls` defines `ICadMacroHost` (`UnavailableReason`, `CheckAsync`, `RunAsync`, `OpenAsync`, `SaveAsync`) and `CadWorkspace.MacroHost`, so the editor never references Roslyn. `CadSpace.App` supplies `MacroHost`:

- **Desktop:** compiles on a background thread, runs on the UI thread and reports warnings in the output.
- **Browser:** a stub whose `UnavailableReason` explains that macros cannot run; open and save still work.

The `CADSPACE_MACROS` compilation symbol and the `CadSpace.Scripting` project reference are defined for `net10.0-desktop` only.

### Headless use

```csharp
var session = new CadSession(new CadDocument());
var context = new MacroContext(session, output: Console.WriteLine);
var result = await new MacroRunner().RunAsync("Circle(P(0, 0), 5);", context);
Console.WriteLine(result.Summary);
```

## Limits and security

- **Macros are trusted code.** They run unsandboxed with the application's permissions (files, network, processes) and may use `#r` and `#load`. Only run macros you wrote or have read.
- Undo, Redo and loading another drawing are refused while a macro runs.
- A tight loop that calls no API member cannot be stopped and freezes the UI. Call `ThrowIfCancelled()` in long loops.
- Each distinct source compiles to an in-memory assembly that is never unloaded; the 16 most recent sources are cached.
- Source is limited to 1,000,000 characters.
- The first run of a source includes compilation (typically one to a few seconds); cached reruns are much faster.

## Verification

```sh
dotnet run --project tests/CadSpace.Scripting.Tests -c Release
```

The suite covers single-step Undo, rollback on errors and cancellation, line-numbered diagnostics, command integration, locked layers, transaction rules and the source size limit.
