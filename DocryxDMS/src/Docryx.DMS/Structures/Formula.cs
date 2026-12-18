using System.Globalization;

namespace Docryx.DMS.Structures;

/// <summary>
/// A formula of a computed field, e.g. <c>round(quantity * unitPrice, 2)</c> or <c>sum(items.total)</c>.
/// </summary>
/// <remarks>
/// <para>Syntax: decimal numbers (<c>0.21</c>), field names, <c>+ - * /</c>, parentheses and the functions
/// <c>sum(collection.field)</c>, <c>count(collection)</c>, <c>round(x)</c> / <c>round(x, decimals)</c>,
/// <c>min(a, b, …)</c>, <c>max(a, b, …)</c> and <c>abs(x)</c>.</para>
/// <para>In an item of a collection a name refers to the item's field first, then to a top-level field.
/// Empty values count as 0. Division by zero makes the result empty.</para>
/// </remarks>
public sealed class Formula
{
    private readonly Node root;

    private Formula(string text, Node root)
    {
        Text = text;
        this.root = root;
    }

    /// <summary>The formula text.</summary>
    public string Text { get; }

    /// <summary>Plain field names the formula reads (without <c>sum</c>/<c>count</c> arguments).</summary>
    public IReadOnlySet<string> Fields => Collect(root).OfType<FieldNode>().Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>Collections the formula aggregates, with the item field (null for <c>count</c>).</summary>
    public IReadOnlyList<(string Collection, string? Field)> Aggregates =>
        Collect(root).OfType<AggregateNode>().Select(a => (a.Collection, a.Field)).ToList();

    /// <summary>Parses a formula.</summary>
    /// <exception cref="FormulaException">The text is not a valid formula.</exception>
    public static Formula Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parser = new Parser(text);
        var node = parser.ParseExpression();
        parser.ExpectEnd();
        return new Formula(text, node);
    }

    /// <summary>
    /// Computes the value. <paramref name="field"/> returns the value of a plain name (null = empty),
    /// <paramref name="collection"/> returns the values of <c>collection.field</c> of all items
    /// (for <c>count</c> the field is null and one entry per item is expected).
    /// Returns null when the formula divides by zero.
    /// </summary>
    public decimal? Evaluate(Func<string, decimal?> field, Func<string, string?, IEnumerable<decimal?>> collection)
    {
        try
        {
            return root.Evaluate(field, collection);
        }
        catch (DivideByZeroException)
        {
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public override string ToString() => Text;

    private static IEnumerable<Node> Collect(Node node) =>
        new[] { node }.Concat(node.Children.SelectMany(Collect));

    private abstract class Node
    {
        public virtual IEnumerable<Node> Children => [];

        public abstract decimal Evaluate(Func<string, decimal?> field, Func<string, string?, IEnumerable<decimal?>> collection);
    }

    private sealed class NumberNode(decimal value) : Node
    {
        public override decimal Evaluate(Func<string, decimal?> field, Func<string, string?, IEnumerable<decimal?>> collection) => value;
    }

    private sealed class FieldNode(string name) : Node
    {
        public string Name { get; } = name;

        public override decimal Evaluate(Func<string, decimal?> field, Func<string, string?, IEnumerable<decimal?>> collection) =>
            field(Name) ?? 0m;
    }

    private sealed class AggregateNode(string function, string collection, string? field) : Node
    {
        public string Collection { get; } = collection;

        public string? Field { get; } = field;

        public override decimal Evaluate(Func<string, decimal?> fieldValue, Func<string, string?, IEnumerable<decimal?>> values) =>
            function == "count"
                ? values(Collection, null).Count()
                : values(Collection, Field).Sum(v => v ?? 0m);
    }

    private sealed class UnaryNode(Node operand) : Node
    {
        public override IEnumerable<Node> Children => [operand];

        public override decimal Evaluate(Func<string, decimal?> field, Func<string, string?, IEnumerable<decimal?>> collection) =>
            -operand.Evaluate(field, collection);
    }

    private sealed class BinaryNode(char op, Node left, Node right) : Node
    {
        public override IEnumerable<Node> Children => [left, right];

        public override decimal Evaluate(Func<string, decimal?> field, Func<string, string?, IEnumerable<decimal?>> collection)
        {
            var a = left.Evaluate(field, collection);
            var b = right.Evaluate(field, collection);
            return op switch
            {
                '+' => a + b,
                '-' => a - b,
                '*' => a * b,
                _ => a / b,
            };
        }
    }

    private sealed class CallNode(string function, IReadOnlyList<Node> args) : Node
    {
        public override IEnumerable<Node> Children => args;

        public override decimal Evaluate(Func<string, decimal?> field, Func<string, string?, IEnumerable<decimal?>> collection)
        {
            var values = args.Select(a => a.Evaluate(field, collection)).ToList();
            return function switch
            {
                "round" => Math.Round(values[0], values.Count > 1 ? (int)Math.Clamp(values[1], 0, 10) : 0, MidpointRounding.AwayFromZero),
                "min" => values.Min(),
                "max" => values.Max(),
                _ => Math.Abs(values[0]),
            };
        }
    }

    private sealed class Parser(string text)
    {
        private int position;

        public Node ParseExpression()
        {
            var node = ParseTerm();
            while (TryRead('+', '-') is { } op)
            {
                node = new BinaryNode(op, node, ParseTerm());
            }

            return node;
        }

        public void ExpectEnd()
        {
            SkipSpaces();
            if (position < text.Length)
            {
                throw Error($"unexpected '{text[position]}'");
            }
        }

        private Node ParseTerm()
        {
            var node = ParseUnary();
            while (TryRead('*', '/') is { } op)
            {
                node = new BinaryNode(op, node, ParseUnary());
            }

            return node;
        }

        private Node ParseUnary() => TryRead('-') is not null ? new UnaryNode(ParseUnary()) : TryRead('+') is not null ? ParseUnary() : ParsePrimary();

        private Node ParsePrimary()
        {
            SkipSpaces();
            if (position >= text.Length)
            {
                throw Error("unexpected end");
            }

            var c = text[position];
            if (c == '(')
            {
                position++;
                var inner = ParseExpression();
                Expect(')');
                return inner;
            }

            if (char.IsAsciiDigit(c) || c == '.')
            {
                var start = position;
                while (position < text.Length && (char.IsAsciiDigit(text[position]) || text[position] == '.'))
                {
                    position++;
                }

                return decimal.TryParse(text[start..position], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
                    ? new NumberNode(value)
                    : throw Error($"invalid number '{text[start..position]}'");
            }

            var name = ReadName() ?? throw Error($"unexpected '{c}'");
            if (TryRead('(') is null)
            {
                return new FieldNode(name);
            }

            var function = name.ToLowerInvariant();
            switch (function)
            {
                case "sum":
                    {
                        var collection = ReadName() ?? throw Error("sum(collection.field) expected");
                        Expect('.');
                        var field = ReadName() ?? throw Error("sum(collection.field) expected");
                        Expect(')');
                        return new AggregateNode(function, collection, field);
                    }

                case "count":
                    {
                        var collection = ReadName() ?? throw Error("count(collection) expected");
                        Expect(')');
                        return new AggregateNode(function, collection, null);
                    }

                case "round" or "min" or "max" or "abs":
                    {
                        var args = new List<Node> { ParseExpression() };
                        while (TryRead(',') is not null)
                        {
                            args.Add(ParseExpression());
                        }

                        Expect(')');
                        var valid = function switch
                        {
                            "round" => args.Count is 1 or 2,
                            "abs" => args.Count == 1,
                            _ => args.Count >= 1,
                        };
                        return valid ? new CallNode(function, args) : throw Error($"wrong number of arguments of {function}");
                    }

                default:
                    throw Error($"unknown function '{name}'");
            }
        }

        private string? ReadName()
        {
            SkipSpaces();
            var start = position;
            while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] == '_'))
            {
                position++;
            }

            if (position == start || char.IsAsciiDigit(text[start]))
            {
                position = start;
                return null;
            }

            return text[start..position];
        }

        private char? TryRead(params char[] chars)
        {
            SkipSpaces();
            if (position < text.Length && chars.Contains(text[position]))
            {
                return text[position++];
            }

            return null;
        }

        private void Expect(char c)
        {
            if (TryRead(c) is null)
            {
                throw Error($"'{c}' expected");
            }
        }

        private void SkipSpaces()
        {
            while (position < text.Length && char.IsWhiteSpace(text[position]))
            {
                position++;
            }
        }

        private FormulaException Error(string message) => new(text, $"{message} at position {position + 1}");
    }
}

/// <summary>Raised when a formula cannot be parsed or refers to fields that do not exist.</summary>
public sealed class FormulaException(string formula, string problem)
    : ArgumentException($"Formula '{formula}' is not valid: {problem}.")
{
    /// <summary>The formula text.</summary>
    public string Formula { get; } = formula;

    /// <summary>What is wrong.</summary>
    public string Problem { get; } = problem;
}
