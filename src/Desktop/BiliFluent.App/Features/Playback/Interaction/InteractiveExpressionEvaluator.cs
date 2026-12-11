// Copyright (c) BiliFluent. All rights reserved.

using System.Globalization;

namespace BiliCopilot.UI.Features.Playback.Interaction;

/// <summary>Interprets Stein expressions without executing platform actions or loading code.</summary>
internal static class InteractiveExpressionEvaluator
{
    private const int MaxLength = 512;
    private const int MaxTokens = 128;
    private const int MaxDepth = 32;

    internal static bool TryEvaluate(string expression, IReadOnlyDictionary<string, double> variables, out double value)
    {
        value = 0;
        if (expression.Length > MaxLength) return false;
        try
        {
            var parser = new Parser(expression, variables);
            var result = parser.Expression(1, 0, evaluate: true);
            parser.Expect(Token.End);
            value = result;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    internal static bool TryApply(string? action, Dictionary<string, double> variables)
    {
        if (string.IsNullOrWhiteSpace(action)) return true;
        if (action.Length > MaxLength) return false;
        // Values assigned by earlier statements are visible to later ones. Commit only a valid script.
        var staged = new Dictionary<string, double>(variables, variables.Comparer);
        try
        {
            var parser = new Parser(action, staged);
            do
            {
                var name = parser.VariableName;
                parser.Expect(Token.Variable);
                parser.Expect(Token.Assign);
                staged[name] = parser.Expression(1, 0, evaluate: true);
            }
            while (parser.Take(Token.Semicolon) && parser.Current != Token.End);
            parser.Expect(Token.End);
        }
        catch (FormatException)
        {
            return false;
        }

        foreach (var (name, value) in staged) variables[name] = value;
        return true;
    }

    private enum Token
    {
        End, Number, Variable, Left, Right, Semicolon, Assign,
        Plus, Minus, Multiply, Divide, Not, Equal, NotEqual,
        Greater, GreaterOrEqual, Less, LessOrEqual, And, Or,
    }

    private sealed class Parser
    {
        private readonly string _source;
        private readonly IReadOnlyDictionary<string, double> _variables;
        private int _offset;
        private int _count;
        private double _number;

        internal Parser(string source, IReadOnlyDictionary<string, double> variables)
        {
            _source = source;
            _variables = variables;
            Next();
        }

        internal Token Current { get; private set; }
        internal string VariableName { get; private set; } = string.Empty;

        internal bool Take(Token token)
        {
            if (Current != token) return false;
            if (token != Token.End) Next();
            return true;
        }

        internal void Expect(Token token)
        {
            if (!Take(token)) throw Invalid();
        }

        internal double Expression(int minPrecedence, int depth, bool evaluate)
        {
            var left = Primary(depth, evaluate);
            while (Precedence(Current) is var precedence && precedence >= minPrecedence)
            {
                var op = Current;
                Next();
                // The RHS is always parsed, but a short-circuited branch can't read or calculate values.
                var evaluateRight = evaluate && (op != Token.And || left != 0) && (op != Token.Or || left == 0);
                var right = Expression(precedence + 1, depth + 1, evaluateRight);
                if (!evaluate) continue;
                left = op switch
                {
                    Token.Plus => left + right,
                    Token.Minus => left - right,
                    Token.Multiply => left * right,
                    Token.Divide => left / right,
                    Token.Equal => Boolean(left == right),
                    Token.NotEqual => Boolean(left != right),
                    Token.Less => Boolean(left < right),
                    Token.LessOrEqual => Boolean(left <= right),
                    Token.Greater => Boolean(left > right),
                    Token.GreaterOrEqual => Boolean(left >= right),
                    Token.And => Boolean(left != 0 && right != 0),
                    Token.Or => Boolean(left != 0 || right != 0),
                    _ => throw Invalid(),
                };
                if (!double.IsFinite(left)) throw Invalid();
            }

            return left;
        }

        private double Primary(int depth, bool evaluate)
        {
            if (depth > MaxDepth) throw Invalid();
            var token = Current;
            if (token is Token.Plus or Token.Minus or Token.Not)
            {
                Next();
                var operand = Primary(depth + 1, evaluate);
                return token switch { Token.Minus => -operand, Token.Not => Boolean(operand == 0), _ => operand };
            }

            if (Take(Token.Left))
            {
                var inner = Expression(1, depth + 1, evaluate);
                Expect(Token.Right);
                return inner;
            }

            double value;
            if (token == Token.Number) value = _number;
            else if (token == Token.Variable)
            {
                if (!evaluate) value = 0;
                else if (!_variables.TryGetValue(VariableName, out value)) throw Invalid();
            }
            else throw Invalid();
            if (evaluate && !double.IsFinite(value)) throw Invalid();
            Next();
            return value;
        }

        private void Next()
        {
            while (_offset < _source.Length && char.IsWhiteSpace(_source[_offset])) ++_offset;
            if (_offset == _source.Length) { Current = Token.End; return; }
            if (++_count > MaxTokens) throw Invalid();
            var start = _offset;
            var c = _source[_offset++];
            if (c == '$')
            {
                while (_offset < _source.Length && (char.IsAsciiLetterOrDigit(_source[_offset]) || _source[_offset] == '_')) ++_offset;
                if (_offset == start + 1) throw Invalid();
                VariableName = _source[start.._offset];
                Current = Token.Variable;
                return;
            }

            if (char.IsAsciiDigit(c) || c == '.')
            {
                ConsumeDigits();
                if (c != '.' && Consume('.')) ConsumeDigits();
                if (Consume('e') || Consume('E'))
                {
                    if (!Consume('+')) Consume('-');
                    ConsumeDigits();
                }

                if (!double.TryParse(_source.AsSpan(start, _offset - start), NumberStyles.Float, CultureInfo.InvariantCulture, out _number)
                    || !double.IsFinite(_number)) throw Invalid();
                Current = Token.Number;
                return;
            }

            Current = c switch
            {
                '(' => Token.Left, ')' => Token.Right, ';' => Token.Semicolon,
                '+' => Token.Plus, '-' => Token.Minus, '*' => Token.Multiply, '/' => Token.Divide,
                '!' => Consume('=') ? Token.NotEqual : Token.Not,
                '=' => Consume('=') ? Token.Equal : Token.Assign,
                '<' => Consume('=') ? Token.LessOrEqual : Token.Less,
                '>' => Consume('=') ? Token.GreaterOrEqual : Token.Greater,
                '&' when Consume('&') => Token.And,
                '|' when Consume('|') => Token.Or,
                _ => throw Invalid(),
            };
        }

        private void ConsumeDigits()
        {
            while (_offset < _source.Length && char.IsAsciiDigit(_source[_offset])) ++_offset;
        }

        private bool Consume(char c)
        {
            if (_offset >= _source.Length || _source[_offset] != c) return false;
            ++_offset;
            return true;
        }

        private static int Precedence(Token token)
            => token switch
            {
                Token.Or => 1,
                Token.And => 2,
                Token.Equal or Token.NotEqual => 3,
                Token.Greater or Token.GreaterOrEqual or Token.Less or Token.LessOrEqual => 4,
                Token.Plus or Token.Minus => 5,
                Token.Multiply or Token.Divide => 6,
                _ => 0,
            };

        private static double Boolean(bool value) => value ? 1 : 0;
        private static FormatException Invalid() => new("Invalid Stein expression.");
    }
}
