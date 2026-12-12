using CadSpace.Engine;
using CadSpace.Geometry;
using CadSpace.Model;
using CadSpace.Scripting;

var tests = new List<(string Name, Func<Task> Run)>();
var runner = new MacroRunner();

void Test(string name, Func<Task> run)
{
    tests.Add((name, run));
}

void Check(bool condition, string message = "Assertion failed")
{
    if (!condition)
    {
        throw new Exception(message);
    }
}

(CadSession Session, MacroContext Context) Create(CancellationToken cancellationToken = default)
{
    var session = new CadSession(new CadDocument());
    var context = new MacroContext(session, new CommandEngine(session), null, cancellationToken);
    return (session, context);
}

Test("helpers create geometry with current properties as one undo step", async () =>
{
    var (session, context) = Create();

    var result = await runner.RunAsync(
        """
        UseLayer("Walls", 0xFFFF0000);
        for (var i = 0; i < 10; i++)
        {
            Line(P(i * 10, 0), P(i * 10, 50));
        }

        Circle(P(0, 0), 25);
        Rectangle(P(0, 0), P(100, 50));
        Print($"Lines: {EntitiesOf<LineEntity>().Count()}");
        return Entities.Count();
        """,
        context);

    var drawing = session.Document.Drawing;
    Check(result.Success, result.Summary);
    Check(Equals(result.ReturnValue, 12), $"Unexpected result {result.ReturnValue}");
    Check(drawing.Entities.All(e => e.Layer == "Walls"));
    Check(drawing.Layers["Walls"].Color == 0xFFFF0000);
    Check(context.Output.Contains("Lines: 10"));

    session.Document.Undo();
    var undone = session.Document.Drawing;
    Check(undone.Entities.IsEmpty && !undone.Layers.ContainsKey("Walls"), "One Undo must revert the whole macro.");
    Check(!session.Document.CanUndo);

    session.Document.Redo();
    Check(session.Document.Drawing.Entities.Length == 12);
});

Test("System.Math is imported statically and degree helpers work", async () =>
{
    var (_, context) = Create();

    var result = await runner.RunAsync("var p = Polar(P(0, 0), 10, 90); return Round(p.Y, 6) + Sqrt(16) + PI * 0;", context);

    Check(result.Success, result.Summary);
    Check(Equals(result.ReturnValue, 14d), $"Unexpected {result.ReturnValue}");
});

Test("compile errors report line numbers and do not touch the drawing", async () =>
{
    var (session, context) = Create();
    const string Code = "Line(P(0, 0), P(1, 1));\nvar x = undefinedName;";

    var diagnostics = runner.Compile(Code);
    Check(diagnostics.Any(d => d.IsError && d.Line == 2), string.Join("\n", diagnostics));

    var result = await runner.RunAsync(Code, context);
    Check(!result.Success && !result.Cancelled && result.Diagnostics.Any(d => d.IsError));
    Check(session.Document.Drawing.Entities.IsEmpty && !session.Document.CanUndo);
});

Test("runtime exceptions roll back every edit and name the macro line", async () =>
{
    var (session, context) = Create();
    session.Add("Seed", new LineEntity(default, new Vec3(1, 0, 0)));
    var before = session.Document.Drawing;

    var result = await runner.RunAsync(
        "Circle(P(0, 0), 5);\nCircle(P(0, 0), 6);\nthrow new InvalidOperationException(\"boom\");",
        context);

    Check(!result.Success && result.Error!.Contains("boom") && result.Error.StartsWith("Line 3"), result.Summary);
    Check(session.Document.Drawing == before, "Drawing must be restored.");
    Check(session.Document.CanUndo && !session.Document.InTransaction);

    session.Document.Undo();
    Check(session.Document.Drawing.Entities.IsEmpty, "The existing Undo history must be retained.");
});

Test("validation failures inside the model roll back", async () =>
{
    var (session, context) = Create();

    var result = await runner.RunAsync("Circle(P(0, 0), 5); Circle(P(0, 0), -1);", context);

    Check(!result.Success && result.Error!.Contains("radius"), result.Summary);
    Check(session.Document.Drawing.Entities.IsEmpty);
});

Test("cancellation during a run restores the drawing", async () =>
{
    using var cancellation = new CancellationTokenSource();
    var (session, context) = Create(cancellation.Token);

    var task = runner.RunAsync(
        """
        for (var i = 0; ; i++)
        {
            Line(P(i, 0), P(i, 1));
            if (i == 5)
            {
                await Task.Delay(50);
            }
        }
        """,
        context);
    cancellation.Cancel();
    var result = await task;

    Check(result.Cancelled && !result.Success, result.Summary);
    Check(session.Document.Drawing.Entities.IsEmpty && !session.Document.InTransaction);
});

Test("command engine runs typed commands and forwards messages", async () =>
{
    var (session, context) = Create();

    var result = await runner.RunAsync(
        """
        Command("LINE", P(0, 0), P(10, 0), "10,10", "");
        Command("CIRCLE", "50,50", 5);
        Command("DIST", P(0, 0), P(3, 4));
        """,
        context);

    var entities = session.Document.Drawing.Entities;
    Check(result.Success, result.Summary);
    Check(entities.OfType<LineEntity>().Count() == 2);
    Check(entities.OfType<CircleEntity>().Single().Radius == 5);
    Check(context.Output.Any(m => m.StartsWith("Distance = 5")), string.Join("|", context.Output));

    session.Document.Undo();
    Check(session.Document.Drawing.Entities.IsEmpty, "Command edits share the macro Undo step.");
});

Test("command failures surface in output and unused inputs are rejected", async () =>
{
    var (_, context) = Create();

    var result = await runner.RunAsync("""Command("CIRCLE", P(0, 0), -5, P(1, 1));""", context);

    Check(!result.Success && result.Error!.Contains("ended before"), result.Summary);
    Check(context.Output.Count > 0);
});

Test("selection, transform, replace, copy and erase", async () =>
{
    var (session, context) = Create();

    var result = await runner.RunAsync(
        """
        var a = Circle(P(0, 0), 5);
        var b = Line(P(0, 0), P(10, 0));
        Move([a, b], P(100, 0));
        Replace(((CircleEntity)Find(a.Id)!) with { Radius = 7 });
        var copies = Copy([Find(b.Id)!], Transform3.Translation(P(0, 20)));
        Select(copies.ToArray());
        Erase(Find(b.Id)!);
        return Selection.Length;
        """,
        context);

    Check(result.Success, result.Summary);
    Check(Equals(result.ReturnValue, 1));

    var circle = session.Document.Drawing.Entities.OfType<CircleEntity>().Single();
    Check(circle.Radius == 7 && circle.Center == new Vec3(100, 0, 0));

    var line = session.Document.Drawing.Entities.OfType<LineEntity>().Single();
    Check(line.Start == new Vec3(100, 20, 0) && session.Selection.Contains(line.Id));
});

Test("locked layers are respected", async () =>
{
    var (session, context) = Create();
    session.Document.Edit("Lock", d => d with { Layers = d.Layers.SetItem("0", d.Layers["0"] with { Locked = true }) });

    var result = await runner.RunAsync("Line(P(0, 0), P(1, 1));", context);

    Check(!result.Success && result.Error!.Contains("locked"), result.Summary);
});

Test("undo and nested transactions are refused while a macro runs", async () =>
{
    var (session, context) = Create();
    session.Add("Seed", new PointEntity(default));

    var result = await runner.RunAsync("Line(P(0, 0), P(1, 1)); Document.Undo();", context);
    Check(!result.Success && result.Error!.Contains("Undo"), result.Summary);
    Check(session.Document.Drawing.Entities.Length == 1);

    using (session.Document.BeginTransaction("Outer"))
    {
        var nested = await runner.RunAsync("return 1;", new MacroContext(session));
        Check(!nested.Success && nested.Error!.Contains("still open"), nested.Summary);
    }

    Check(!session.Document.InTransaction);
});

Test("document transactions commit once, roll back, and ignore empty transactions", () =>
{
    var document = new CadDocument();
    var changes = 0;
    document.Changed += () => changes++;

    using (var transaction = document.BeginTransaction("Batch"))
    {
        document.Add("a", new PointEntity(default));
        document.Add("b", new PointEntity(new Vec3(1, 0, 0)));
        transaction.Commit();
    }

    Check(document.Drawing.Entities.Length == 2 && document.CanUndo);
    document.Undo();
    Check(document.Drawing.Entities.IsEmpty && !document.CanUndo);

    using (document.BeginTransaction("Discard"))
    {
        document.Add("a", new PointEntity(default));
    }

    Check(document.Drawing.Entities.IsEmpty && !document.CanUndo && document.CanRedo, "Rollback must not create Undo or clear Redo.");

    using (var transaction = document.BeginTransaction("Empty"))
    {
        transaction.Commit();
    }

    Check(!document.CanUndo && document.CanRedo, "An empty transaction must not touch history.");
    Check(changes > 0);
    return Task.CompletedTask;
});

Test("compiled macros are cached and source size is bounded", async () =>
{
    for (var i = 0; i < 3; i++)
    {
        var result = await runner.RunAsync("return 42;", Create().Context);
        Check(result.Success && Equals(result.ReturnValue, 42));
    }

    var tooLarge = await runner.RunAsync(new string(' ', MacroRunner.MaximumCharacters + 1), Create().Context);
    Check(!tooLarge.Success && tooLarge.Diagnostics.Single().Id == "CAD0001");
});

var failed = 0;
foreach (var (name, run) in tests)
{
    try
    {
        await run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {name}: {error}");
    }
}

Console.WriteLine($"{tests.Count - failed}/{tests.Count} macro regressions passed.");
return failed == 0 ? 0 : 1;
