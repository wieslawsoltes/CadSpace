using System.Collections.Immutable;
using System.Globalization;
using CadSpace.Engine;
using CadSpace.Geometry;
using CadSpace.Model;

namespace CadSpace.Scripting;

/// <summary>
/// Provides the globals visible to a C# macro.
/// </summary>
/// <remarks>
/// Every public member can be called directly from macro code, for example
/// <c>Line(P(0, 0), P(100, 0));</c>. All edits go through the session and the document, so
/// validation, locked-layer checks and current properties apply exactly as they do for
/// interactive commands. Angles are in degrees.
/// </remarks>
public class MacroContext
{
    private const string EditName = "Macro";

    private readonly List<string> _output = [];
    private readonly Action<string>? _sink;

    /// <summary>
    /// Initializes a new instance of the <see cref="MacroContext"/> class.
    /// </summary>
    /// <param name="session">The editing session the macro changes.</param>
    /// <param name="commands">
    /// The command engine bound to <paramref name="session"/>, or <see langword="null"/> to create one.
    /// </param>
    /// <param name="output">Receives each printed line as it is produced.</param>
    /// <param name="cancellationToken">A token that stops the macro at the next API call.</param>
    public MacroContext(
        CadSession session,
        CommandEngine? commands = null,
        Action<string>? output = null,
        CancellationToken cancellationToken = default)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        Commands = commands ?? new CommandEngine(session);
        if (!ReferenceEquals(Commands.Session, session))
        {
            throw new ArgumentException("The command engine belongs to another session.", nameof(commands));
        }

        _sink = output;
        CancellationToken = cancellationToken;
    }

    /// <summary>
    /// Gets the editing session: selection, current layer, linetype and color, and drafting modes.
    /// </summary>
    public CadSession Session { get; }

    /// <summary>
    /// Gets the command engine that the command line also uses.
    /// </summary>
    public CommandEngine Commands { get; }

    /// <summary>
    /// Gets the document that owns the drawing and its Undo history.
    /// </summary>
    public CadDocument Document => Session.Document;

    /// <summary>
    /// Gets the current immutable drawing. It changes after every edit, so read it again after modifying.
    /// </summary>
    public Drawing Drawing => Session.Document.Drawing;

    /// <summary>
    /// Gets the token that signals the user pressed Stop or closed the editor.
    /// </summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>
    /// Gets the printed lines and command messages, in order.
    /// </summary>
    public IReadOnlyList<string> Output => _output;

    /// <summary>
    /// Gets the visible entities of the active layout, in drawing order.
    /// </summary>
    public IEnumerable<Entity> Entities => Drawing.Entities.Where(Session.IsVisible);

    /// <summary>
    /// Gets the selected entities, in drawing order.
    /// </summary>
    public Entity[] Selection => Session.SelectedEntities();

    /// <summary>
    /// Gets the layer names of the drawing.
    /// </summary>
    public IEnumerable<string> Layers => Drawing.Layers.Keys;

    /// <summary>
    /// Creates a world coordinate.
    /// </summary>
    public static Vec3 P(double x, double y, double z = 0)
    {
        return new Vec3(x, y, z);
    }

    /// <summary>
    /// Gets the point at a distance and XY angle, in degrees, from an origin.
    /// </summary>
    public static Vec3 Polar(Vec3 origin, double distance, double angleDegrees)
    {
        return GeometryMath.OnCircle(origin, distance, angleDegrees);
    }

    /// <summary>
    /// Writes a line to the macro output. Numbers use the invariant culture.
    /// </summary>
    public void Print(object? value = null)
    {
        var text = value switch
        {
            null => string.Empty,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };

        _output.Add(text);
        _sink?.Invoke(text);
    }

    /// <summary>
    /// Throws <see cref="OperationCanceledException"/> when the user stopped the macro.
    /// Call it inside long loops that use no other macro API.
    /// </summary>
    public void ThrowIfCancelled()
    {
        CancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Gets the visible entities of type <typeparamref name="T"/> in the active layout.
    /// </summary>
    public IEnumerable<T> EntitiesOf<T>()
        where T : Entity
    {
        return Entities.OfType<T>();
    }

    /// <summary>
    /// Finds an entity by identifier, or returns <see langword="null"/>.
    /// </summary>
    public Entity? Find(Guid id)
    {
        return Session.FindEntity(id);
    }

    /// <summary>
    /// Changes the selection. Hidden entities are ignored.
    /// </summary>
    public void Select(IEnumerable<Entity> entities, SelectionMode mode = SelectionMode.Replace)
    {
        ThrowIfCancelled();
        Session.ApplySelection(entities.Select(e => e.Id).ToArray(), mode);
    }

    /// <summary>
    /// Replaces the selection with the given entities.
    /// </summary>
    public void Select(params Entity[] entities)
    {
        Select(entities.AsEnumerable());
    }

    /// <summary>
    /// Selects every visible entity of the active layout.
    /// </summary>
    public void SelectAll()
    {
        ThrowIfCancelled();
        Session.SelectAll();
    }

    /// <summary>
    /// Clears the selection.
    /// </summary>
    public void ClearSelection()
    {
        Session.ApplySelection([]);
    }

    /// <summary>
    /// Adds an entity with the current layer, layout, linetype, color and line weight.
    /// </summary>
    /// <returns>The stored entity.</returns>
    public T Add<T>(T entity)
        where T : Entity
    {
        return (T)AddRange([entity])[0];
    }

    /// <summary>
    /// Adds several entities as one edit.
    /// </summary>
    /// <returns>The stored entities, in the same order.</returns>
    public IReadOnlyList<Entity> AddRange(IEnumerable<Entity> entities)
    {
        ThrowIfCancelled();

        var items = entities.ToArray();
        if (items.Length == 0)
        {
            return [];
        }

        Session.Add(EditName, items);

        // CadDocument.Add appends, so the stored entities are the last ones in the drawing.
        var all = Drawing.Entities;
        return all.Skip(all.Length - items.Length).ToArray();
    }

    /// <summary>
    /// Adds a line.
    /// </summary>
    public LineEntity Line(Vec3 start, Vec3 end)
    {
        return Add(new LineEntity(start, end));
    }

    /// <summary>
    /// Adds a point.
    /// </summary>
    public PointEntity Point(Vec3 position)
    {
        return Add(new PointEntity(position));
    }

    /// <summary>
    /// Adds a circle.
    /// </summary>
    public CircleEntity Circle(Vec3 center, double radius)
    {
        return Add(new CircleEntity(center, radius));
    }

    /// <summary>
    /// Adds a counterclockwise arc.
    /// </summary>
    public ArcEntity Arc(Vec3 center, double radius, double startDegrees, double endDegrees)
    {
        return Add(new ArcEntity(center, radius, startDegrees, endDegrees));
    }

    /// <summary>
    /// Adds an ellipse.
    /// </summary>
    /// <param name="center">The center point.</param>
    /// <param name="majorAxis">The vector from the center to the end of the major axis.</param>
    /// <param name="ratio">The ratio of the minor axis to the major axis.</param>
    public EllipseEntity Ellipse(Vec3 center, Vec3 majorAxis, double ratio)
    {
        return Add(new EllipseEntity(center, majorAxis, ratio));
    }

    /// <summary>
    /// Adds a polyline with the current polyline width.
    /// </summary>
    public PolylineEntity Polyline(IEnumerable<Vec3> points, bool closed = false)
    {
        var polyline = PolylineEntity.FromPoints(points, closed) with
        {
            ConstantWidth = Session.CurrentPolylineWidth,
        };

        return Add(polyline);
    }

    /// <summary>
    /// Adds an open polyline through the given points.
    /// </summary>
    public PolylineEntity Polyline(params Vec3[] points)
    {
        return Polyline(points, false);
    }

    /// <summary>
    /// Adds a closed rectangular polyline from two opposite corners.
    /// </summary>
    public PolylineEntity Rectangle(Vec3 corner, Vec3 opposite)
    {
        Vec3[] points =
        [
            corner,
            new Vec3(opposite.X, corner.Y, corner.Z),
            new Vec3(opposite.X, opposite.Y, corner.Z),
            new Vec3(corner.X, opposite.Y, corner.Z),
        ];

        return Polyline(points, true);
    }

    /// <summary>
    /// Adds single-line text.
    /// </summary>
    public TextEntity Text(Vec3 position, string text, double height = 12, double rotationDegrees = 0)
    {
        return Add(new TextEntity(position, text, height, rotationDegrees));
    }

    /// <summary>
    /// Inserts a reference to an existing block.
    /// </summary>
    public BlockReferenceEntity Insert(string block, Vec3 position, double scale = 1, double rotationDegrees = 0)
    {
        if (!Drawing.Blocks.ContainsKey(block))
        {
            throw new ArgumentException($"Block not found: {block}", nameof(block));
        }

        return Add(new BlockReferenceEntity(block, position, new Vec3(scale, scale, scale), rotationDegrees));
    }

    /// <summary>
    /// Replaces stored entities that have the same identifier, for example
    /// <c>Replace(circle with { Radius = 5 })</c>.
    /// </summary>
    public void Replace(params Entity[] updated)
    {
        ThrowIfCancelled();
        if (updated.Length == 0)
        {
            return;
        }

        var replacements = updated.ToDictionary(e => e.Id);
        CheckEditable(replacements.Keys);
        Document.Edit(EditName, drawing => drawing with
        {
            Entities = drawing.Entities.Select(e => replacements.GetValueOrDefault(e.Id) ?? e).ToImmutableArray(),
        });
    }

    /// <summary>
    /// Erases entities.
    /// </summary>
    public void Erase(IEnumerable<Entity> entities)
    {
        ThrowIfCancelled();

        var ids = entities.Select(e => e.Id).ToHashSet();
        if (ids.Count == 0)
        {
            return;
        }

        CheckEditable(ids);
        Document.Edit(EditName, drawing => drawing with
        {
            Entities = drawing.Entities.Where(e => !ids.Contains(e.Id)).ToImmutableArray(),
        });
    }

    /// <summary>
    /// Erases the given entities.
    /// </summary>
    public void Erase(params Entity[] entities)
    {
        Erase(entities.AsEnumerable());
    }

    /// <summary>
    /// Applies an affine transform to the stored versions of the given entities.
    /// </summary>
    public void Transform(IEnumerable<Entity> entities, Transform3 transform)
    {
        ThrowIfCancelled();

        var items = entities.ToArray();
        CheckEditable(items.Select(e => e.Id));
        Replace(items.Select(e => EntityGeometry.Transform(Find(e.Id) ?? e, transform)).ToArray());
    }

    /// <summary>
    /// Moves entities by a displacement.
    /// </summary>
    public void Move(IEnumerable<Entity> entities, Vec3 delta)
    {
        Transform(entities, Transform3.Translation(delta));
    }

    /// <summary>
    /// Rotates entities about a base point in the XY plane.
    /// </summary>
    public void Rotate(IEnumerable<Entity> entities, Vec3 basePoint, double angleDegrees)
    {
        Transform(entities, Transform3.RotationZ(angleDegrees, basePoint));
    }

    /// <summary>
    /// Scales entities uniformly about a base point.
    /// </summary>
    public void Scale(IEnumerable<Entity> entities, Vec3 basePoint, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            throw new ArgumentException("Scale must be positive.", nameof(factor));
        }

        Transform(entities, Transform3.Scaling(new Vec3(factor, factor, factor), basePoint));
    }

    /// <summary>
    /// Copies entities with new identifiers, applying an optional transform.
    /// </summary>
    /// <returns>The stored copies.</returns>
    public IReadOnlyList<Entity> Copy(IEnumerable<Entity> entities, Transform3? transform = null)
    {
        ThrowIfCancelled();

        var applied = transform ?? Transform3.Translation(default);
        var copies = entities.Select(e => EntityGeometry.Transform(e, applied, true)).ToArray();
        if (copies.Length == 0)
        {
            return [];
        }

        Document.Add(EditName, copies);
        return copies.Select(c => Find(c.Id)!).ToArray();
    }

    /// <summary>
    /// Applies an arbitrary drawing edit with full validation.
    /// </summary>
    public void Edit(Func<Drawing, Drawing> edit)
    {
        ThrowIfCancelled();
        Document.Edit(EditName, edit);
    }

    /// <summary>
    /// Creates the layer if needed, optionally sets its ARGB color, and makes it current.
    /// </summary>
    public void UseLayer(string name, uint? color = null)
    {
        ThrowIfCancelled();

        if (!Drawing.Layers.ContainsKey(name))
        {
            Session.AddLayer(name);
        }

        if (color is uint argb && Drawing.Layers[name].Color != argb)
        {
            Session.UpdateLayer(name, Drawing.Layers[name] with { Color = argb });
        }

        Session.CurrentLayer = Drawing.Layers[name].Name;
        Session.Invalidate();
    }

    /// <summary>
    /// Runs a command exactly as typed on the command line.
    /// </summary>
    /// <remarks>
    /// Inputs may be <see cref="Vec3"/> points, numbers or strings: keywords, <c>"x,y"</c>
    /// coordinates, or <c>""</c> for Enter. Command messages go to the macro output.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The command ended before all inputs were used.</exception>
    public void Command(string command, params object[] inputs)
    {
        ThrowIfCancelled();
        Commands.Start(command);

        foreach (var input in inputs)
        {
            ThrowIfCancelled();
            if (!Commands.IsActive)
            {
                throw new InvalidOperationException($"{command} ended before all inputs were used.");
            }

            switch (input)
            {
                case Vec3 point:
                    Commands.Point(point);
                    break;
                case IFormattable number:
                    Commands.Submit(number.ToString(null, CultureInfo.InvariantCulture));
                    break;
                default:
                    Commands.Submit(input?.ToString() ?? string.Empty);
                    break;
            }
        }
    }

    private void CheckEditable(IEnumerable<Guid> ids)
    {
        foreach (var id in ids)
        {
            var entity = Find(id) ?? throw new ArgumentException($"Entity {id} is not in the drawing.");
            if (Drawing.LayerFor(entity).Locked)
            {
                throw new InvalidOperationException($"{entity.Kind} {id} is on locked layer {entity.Layer}.");
            }

            if (entity is OpaqueEntity)
            {
                throw new NotSupportedException("Opaque DXF objects cannot be edited.");
            }
        }
    }
}
