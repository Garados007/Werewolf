using System.Collections.Generic;
using System.Linq;

namespace W5Logic.Syntax;

/// <summary>
/// An element of the syntax tree with its place: a <see cref="SyntaxNode"/> or a
/// <see cref="SyntaxToken"/>. Created on demand from the green tree.
/// </summary>
public abstract class SyntaxElement
{
    private protected SyntaxElement(SyntaxNode? parent, int position, int field)
    {
        Parent = parent;
        Position = position;
        Field = field;
    }

    public SyntaxNode? Parent { get; }

    /// <summary>The start including the leading trivia.</summary>
    public int Position { get; }

    /// <summary>The field of the parent node this element belongs to (-1: none).</summary>
    public int Field { get; }

    public abstract GreenElement GreenElement { get; }

    public int Kind => GreenElement.Kind;

    public TextSpan FullSpan => new(Position, GreenElement.FullWidth);

    /// <summary>The span without the leading trivia of the first token.</summary>
    public abstract TextSpan Span { get; }

    public string ToFullString() => GreenElement.ToFullString();
}

public sealed class SyntaxToken : SyntaxElement
{
    internal SyntaxToken(GreenToken green, SyntaxNode? parent, int position, int field)
        : base(parent, position, field) => Green = green;

    public GreenToken Green { get; }

    public override GreenElement GreenElement => Green;

    public string Text => Green.Text;

    public bool IsMissing => Green.IsMissing;

    public IReadOnlyList<GreenTrivia> Leading => Green.Leading;

    public override TextSpan Span => new(Position + Green.LeadingWidth, Green.Text.Length);

    public override string ToString() => Text;
}

public sealed class SyntaxNode : SyntaxElement
{
    private IReadOnlyList<SyntaxElement>? children;

    public SyntaxNode(GreenNode green, SyntaxNode? parent, int position, int field)
        : base(parent, position, field) => Green = green;

    public GreenNode Green { get; }

    public override GreenElement GreenElement => Green;

    public IReadOnlyList<SyntaxElement> Children
    {
        get
        {
            if (children is not null)
                return children;
            var result = new List<SyntaxElement>(Green.Children.Count);
            var position = Position;
            foreach (var child in Green.Children)
            {
                result.Add(child.Element switch
                {
                    GreenNode node => new SyntaxNode(node, this, position, child.Field),
                    GreenToken token => new SyntaxToken(token, this, position, child.Field),
                    _ => throw new System.InvalidOperationException(),
                });
                position += child.Element.FullWidth;
            }
            return children = result;
        }
    }

    public override TextSpan Span
    {
        get
        {
            // the first token with text or trivia lies in the first child with a width (the
            // children before it are empty); walk down the green tree without creating red nodes
            if (Green.FullWidth == 0)
                return new(Position, 0);
            GreenElement element = Green;
            while (element is GreenNode node)
            {
                foreach (var child in node.Children)
                {
                    if (child.Element.FullWidth > 0)
                    {
                        element = child.Element;
                        break;
                    }
                }
            }
            var start = Position + ((GreenToken)element).LeadingWidth;
            return TextSpan.FromBounds(start, FullSpan.End);
        }
    }

    public SyntaxNode? Node(int field) => Nodes(field).FirstOrDefault();

    public IEnumerable<SyntaxNode> Nodes(int field) => Children.OfType<SyntaxNode>().Where(x => x.Field == field);

    public SyntaxToken? Token(int field) => Tokens(field).FirstOrDefault();

    public IEnumerable<SyntaxToken> Tokens(int field) => Children.OfType<SyntaxToken>().Where(x => x.Field == field);

    public IEnumerable<SyntaxNode> ChildNodes() => Children.OfType<SyntaxNode>();

    public IEnumerable<SyntaxToken> DescendantTokens()
    {
        foreach (var child in Children)
        {
            if (child is SyntaxToken token)
                yield return token;
            else foreach (var inner in ((SyntaxNode)child).DescendantTokens())
                yield return inner;
        }
    }

    public IEnumerable<SyntaxNode> DescendantNodes()
    {
        foreach (var node in ChildNodes())
        {
            yield return node;
            foreach (var inner in node.DescendantNodes())
                yield return inner;
        }
    }

    public override string ToString() => ToFullString().Trim();
}

/// <summary>A typed view of a node (generated per node kind).</summary>
public interface ITypedSyntax
{
    SyntaxNode UnderlyingNode { get; }
}

/// <summary>A parsed text: the root node and the syntax errors.</summary>
public sealed class SyntaxTree(string text, SyntaxNode root, IReadOnlyList<Diagnostic> diagnostics)
{
    public string Text { get; } = text;

    public SyntaxNode Root { get; } = root;

    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;

    public LineMap Lines { get; } = new(text);
}
