using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace W5Logic.Syntax;

/// <summary>
/// The fixed kinds every generated <c>SyntaxKind</c> starts with.
/// </summary>
public static class FixedKinds
{
    public const int None = 0;
    public const int EndOfFile = 1;
    public const int BadToken = 2;
    /// <summary>A node that holds tokens the parser skipped to recover from a syntax error.</summary>
    public const int Error = 3;
}

/// <summary>Whitespace, a comment or a doc comment before a token.</summary>
public sealed record GreenTrivia(int Kind, string Text);

/// <summary>
/// An immutable element of the syntax tree without a position: a token or a node. Green
/// elements only know their width, so they can be shared and built bottom up.
/// </summary>
public abstract class GreenElement
{
    protected GreenElement(int kind) => Kind = kind;

    /// <summary>The kind (a generated <c>SyntaxKind</c> as int).</summary>
    public int Kind { get; }

    /// <summary>The width including the trivia.</summary>
    public abstract int FullWidth { get; }

    /// <summary>Appends the exact source text (with trivia).</summary>
    public abstract void WriteTo(StringBuilder sb);

    public string ToFullString()
    {
        var sb = new StringBuilder();
        WriteTo(sb);
        return sb.ToString();
    }
}

/// <summary>
/// A token with its leading trivia. A missing token (inserted by the error recovery) has no text.
/// </summary>
public sealed class GreenToken : GreenElement
{
    public GreenToken(int kind, string text, IReadOnlyList<GreenTrivia> leading, bool isMissing = false)
        : base(kind)
    {
        Text = text;
        Leading = leading;
        IsMissing = isMissing;
        FullWidth = text.Length + leading.Sum(x => x.Text.Length);
    }

    public string Text { get; }

    public IReadOnlyList<GreenTrivia> Leading { get; }

    public bool IsMissing { get; }

    public int LeadingWidth => FullWidth - Text.Length;

    public override int FullWidth { get; }

    public override void WriteTo(StringBuilder sb)
    {
        foreach (var trivia in Leading)
            _ = sb.Append(trivia.Text);
        _ = sb.Append(Text);
    }
}

/// <summary>
/// A child of a node: the element and the field it belongs to (the index of its label in the
/// node, -1 for an unlabeled element).
/// </summary>
public readonly record struct GreenChild(int Field, GreenElement Element);

public sealed class GreenNode : GreenElement
{
    public GreenNode(int kind, IReadOnlyList<GreenChild> children)
        : base(kind)
    {
        Children = children;
        FullWidth = children.Sum(x => x.Element.FullWidth);
    }

    public IReadOnlyList<GreenChild> Children { get; }

    public override int FullWidth { get; }

    public override void WriteTo(StringBuilder sb)
    {
        foreach (var child in Children)
            child.Element.WriteTo(sb);
    }
}

/// <summary>
/// Builds a green tree from the parser's calls. <see cref="Checkpoint"/> and
/// <see cref="StartNodeAt"/> let a node start before children that are already built (the left
/// operand of an operator).
/// </summary>
public sealed class GreenBuilder
{
    private readonly List<(int Kind, int Field, List<GreenChild> Children)> stack = [(FixedKinds.None, -1, [])];

    private List<GreenChild> Current => stack[^1].Children;

    public void StartNode(int kind, int field) => stack.Add((kind, field, []));

    public void FinishNode()
    {
        var (kind, field, children) = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        Current.Add(new GreenChild(field, new GreenNode(kind, children)));
    }

    public void Add(int field, GreenElement element) => Current.Add(new GreenChild(field, element));

    /// <summary>The place in the current node where the next child goes.</summary>
    public int Checkpoint() => Current.Count;

    /// <summary>
    /// Starts a node that takes the children from <paramref name="checkpoint"/> on; the first of
    /// them gets the field <paramref name="firstField"/> (e.g. the left operand).
    /// </summary>
    public void StartNodeAt(int checkpoint, int kind, int field, int firstField)
    {
        var moved = Current.GetRange(checkpoint, Current.Count - checkpoint);
        Current.RemoveRange(checkpoint, moved.Count);
        if (moved.Count > 0)
            moved[0] = moved[0] with { Field = firstField };
        stack.Add((kind, field, moved));
    }

    /// <summary>The finished tree: one node that holds everything added at the top level.</summary>
    public GreenNode Finish(int rootKind)
    {
        while (stack.Count > 1)
            FinishNode();
        var children = stack[0].Children;
        // the start rule built one node; return it with the tokens after it (end of file)
        if (children.Count > 0 && children[0].Element is GreenNode root && root.Kind == rootKind)
            return new GreenNode(rootKind, [.. root.Children, .. children.Skip(1)]);
        return new GreenNode(rootKind, children);
    }
}
