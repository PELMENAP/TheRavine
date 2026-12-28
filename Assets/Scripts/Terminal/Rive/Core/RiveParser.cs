using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class RiveParser
    {
        private readonly RavineLogger _logger;
        private List<Token> _tokens;
        private int _position;
        private int _depth;
        private int _loopDepth;

        public const int MaxSourceLength = 65536;
        public const int MaxTokens = 16384;
        public const int MaxNestingDepth = 128;
        public const int MaxArrayLiteralLength = 256;
        public const int MaxCallArguments = 16;

        public RiveParser(RavineLogger logger)
        {
            _logger = logger;
        }
        
        private static readonly Dictionary<string, TokenType> Keywords = new()
        {
            ["int"] = TokenType.Int,
            ["if"] = TokenType.If,
            ["else"] = TokenType.Else,
            ["for"] = TokenType.For,
            ["to"] = TokenType.To,
            ["end"] = TokenType.End,
            ["log"] = TokenType.Log,
            ["wait"] = TokenType.Wait,
            ["get"] = TokenType.Get,
            ["send"] = TokenType.Send,
            ["sense"] = TokenType.Sense,
            ["elif"] = TokenType.Elif,
            ["while"] = TokenType.While,
            ["break"] = TokenType.Break,
            ["continue"] = TokenType.Continue
        };
        
        public ProgramNode Parse(string fileName, string content)
        {
            _tokens = null;
            _position = 0;
            _depth = 0;
            _loopDepth = 0;

            if (content.Length > MaxSourceLength)
                throw LogAndThrow($"Source is longer than {MaxSourceLength} characters", 0);

            var lines = PreprocessLines(content);
            _tokens = Tokenize(lines);
            
            var program = new ProgramNode { Name = fileName };
            
            if (Match(TokenType.LeftParen))
            {
                program.Parameters = ParseParameters();
                Consume(TokenType.RightParen, "Expected ')' after parameters");
            }
            
            program.Statements = ParseStatements(TokenType.EOF);
            if (!Check(TokenType.EOF))
                throw LogAndThrow($"Unexpected '{Current().Value}' outside an if block");
            
            return program;
        }
        
        private List<string> PreprocessLines(string content)
        {
            var raw = content.Split('\n');
            var lines = new List<string>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
                lines.Add(raw[i].Trim());
            return lines;
        }
        
        private List<Token> Tokenize(List<string> lines)
        {
            var tokens = new List<Token>();
            
            for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                var line = lines[lineIndex];
                if (line.Length == 0 || line[0] == '&') continue;

                int lineNumber = lineIndex + 1;
                int pos = 0;
                
                while (pos < line.Length)
                {
                    if (char.IsWhiteSpace(line[pos]))
                    {
                        pos++;
                        continue;
                    }
                    
                    if (line[pos] == '>' && pos + 1 < line.Length && line[pos + 1] == '>')
                    {
                        AddToken(tokens, TokenType.Return, ">>", lineNumber);
                        pos += 2;
                        continue;
                    }
                    
                    if (line[pos] == '~')
                    {
                        var cmdEnd = line.Length;
                        AddToken(tokens, TokenType.TerminalCommand, line.Substring(pos, cmdEnd - pos), lineNumber);
                        pos = cmdEnd;
                        continue;
                    }
                    
                    if (pos + 1 < line.Length)
                    {
                        var twoChar = line.Substring(pos, 2);
                        if (twoChar == ">=" || twoChar == "<=" || twoChar == "==" || twoChar == "!=" ||
                                twoChar == "&&" || twoChar == "||")
                        {
                            AddToken(tokens, TokenType.Operator, twoChar, lineNumber);
                            pos += 2;
                            continue;
                        }
                    }
                    
                    if ("(){}=+-*/%<>,[]:!".Contains(line[pos]))
                    {
                        var type = line[pos] switch
                        {
                            '(' => TokenType.LeftParen,
                            ')' => TokenType.RightParen,
                            '{' => TokenType.LeftBrace,
                            '}' => TokenType.RightBrace,
                            '[' => TokenType.LeftBracket,   
                            ']' => TokenType.RightBracket,  
                            '=' => TokenType.Equal,
                            ',' => TokenType.Comma,
                            _ => TokenType.Operator
                        };
                        AddToken(tokens, type, line[pos].ToString(), lineNumber);
                        pos++;
                        continue;
                    }
                    
                    if (char.IsDigit(line[pos]))
                    {
                        int start = pos;
                        while (pos < line.Length && char.IsDigit(line[pos]))
                            pos++;
                        AddToken(tokens, TokenType.Number, line.Substring(start, pos - start), lineNumber);
                        continue;
                    }

                    if (char.IsLetter(line[pos]) || line[pos] == '_')
                    {
                        int start = pos;
                        while (pos < line.Length && (char.IsLetterOrDigit(line[pos]) || line[pos] == '_'))
                            pos++;

                        var word = line.Substring(start, pos - start);
                        var type = Keywords.TryGetValue(word, out var kwType) ? kwType : TokenType.Identifier;
                        AddToken(tokens, type, word, lineNumber);
                        continue;
                    }
                    
                    throw LogAndThrow($"Unexpected character: {line[pos]}", lineNumber);
                }
                
                AddToken(tokens, TokenType.NewLine, "\n", lineNumber);
            }
            
            tokens.Add(new Token(TokenType.EOF, "", lines.Count));
            return tokens;
        }

        private void AddToken(List<Token> tokens, TokenType type, string value, int line)
        {
            if (tokens.Count >= MaxTokens)
                throw LogAndThrow($"Source has more than {MaxTokens} tokens", line);

            tokens.Add(new Token(type, value, line));
        }

        private void EnterNesting()
        {
            if (++_depth > MaxNestingDepth)
                throw LogAndThrow($"Nesting is deeper than {MaxNestingDepth} levels");
        }
        
        private List<string> ParseParameters()
        {
            var parameters = new List<string>();
            
            if (Check(TokenType.RightParen))
                return parameters;
            
            do
            {
                if (parameters.Count >= MaxCallArguments)
                    throw LogAndThrow($"More than {MaxCallArguments} parameters");

                var token = Consume(TokenType.Identifier, "Expected parameter name");
                parameters.Add(token.Value);
            } while (Match(TokenType.Comma));
            
            return parameters;
        }
        
        private List<StatementNode> ParseStatements(TokenType endToken)
        {
            EnterNesting();
            var statements = new List<StatementNode>();
            SkipNewLines();
            
            while (!Check(endToken) && !Check(TokenType.Else) && !Check(TokenType.Elif))
            {
                statements.Add(ParseStatement());
                SkipNewLines();
            }
            
            _depth--;
            return statements;
        }
        
        private StatementNode ParseStatement()
        {
            var lineNumber = Current().Line;
            StatementNode statement;

            if (Match(TokenType.Return))
                statement = new ReturnNode { Value = ParseExpression() };
            else if (Match(TokenType.Int))
                statement = ParseVariableDeclaration();
            else if (Match(TokenType.If))
                statement = ParseIf();
            else if (Match(TokenType.For))
                statement = ParseFor();
            else if (Match(TokenType.While))
                statement = ParseWhile();
            else if (Match(TokenType.Break))
                statement = InsideLoop(new BreakNode(), "break");
            else if (Match(TokenType.Continue))
                statement = InsideLoop(new ContinueNode(), "continue");
            else if (Match(TokenType.Log))
                statement = ParseLog();
            else if (Match(TokenType.Wait))
                statement = ParseWait();
            else if (Match(TokenType.TerminalCommand))
                statement = ParseTerminalCommand(Previous().Value);
            else if (Check(TokenType.Identifier) && Peek(1)?.Type == TokenType.Equal)
                statement = ParseAssignment();
            else if (Check(TokenType.Identifier) && Peek(1)?.Type == TokenType.LeftBracket && Peek(2) != null)
                statement = ParseIndexAssign();
            else if (Check(TokenType.Identifier) && Peek(1)?.Type == TokenType.LeftParen)
                statement = new ExpressionStatementNode { Expression = ParseExpression() };
            else if (Check(TokenType.Identifier))
                statement = ParseImplicitTerminalCommand();
            else
                throw LogAndThrow($"Unexpected token: {Current().Value}");
            
            statement.Line = lineNumber;
            return statement;
        }
        
        private VariableDeclarationNode ParseVariableDeclaration()
        {
            var name = Consume(TokenType.Identifier, "Expected variable name");
            Consume(TokenType.Equal, "Expected '=' in variable declaration");
            var value = ParseExpression();
            
            return new VariableDeclarationNode
            {
                Name = name.Value,
                InitialValue = value
            };
        }
        
        private AssignmentNode ParseAssignment()
        {
            var name = Consume(TokenType.Identifier, "Expected variable name");
            Consume(TokenType.Equal, "Expected '='");
            var value = ParseExpression();
            
            return new AssignmentNode
            {
                VariableName = name.Value,
                Value = value
            };
        }

        private IndexAssignNode ParseIndexAssign()
        {
            var name = Consume(TokenType.Identifier, "Expected array name").Value;
            Consume(TokenType.LeftBracket, "Expected '['");
            var index = ParseExpression();
            Consume(TokenType.RightBracket, "Expected ']'");
            Consume(TokenType.Equal, "Expected '='");
            var value = ParseExpression();
            return new IndexAssignNode { ArrayName = name, Index = index, Value = value };
        }
                
        private IfNode ParseIf()
        {
            var condition = ParseExpression();
            SkipNewLines();
            
            var thenBlock = ParseStatements(TokenType.End);
            List<StatementNode> elseBlock = new();
            
            if (Check(TokenType.Elif))
            {
                EnterNesting();
                var line = Advance().Line;
                var nested = ParseIf();
                nested.Line = line;
                elseBlock.Add(nested);
                _depth--;
            }
            else
            {
                if (Match(TokenType.Else))
                {
                    SkipNewLines();
                    elseBlock = ParseStatements(TokenType.End);
                }

                Consume(TokenType.End, "Expected 'end' after if block");
            }
            
            return new IfNode
            {
                Condition = condition,
                ThenBlock = thenBlock,
                ElseBlock = elseBlock
            };
        }
        
        private ForLoopNode ParseFor()
        {
            var varName = Consume(TokenType.Identifier, "Expected loop variable");
            Consume(TokenType.Equal, "Expected '=' in for loop");
            
            var startExpr = ParseExpression();
            Consume(TokenType.To, "Expected 'to' in for loop");
            
            var endExpr = ParseExpression();
            SkipNewLines();
            
            var body = ParseLoopBody();
            Consume(TokenType.End, "Expected 'end' after for loop");
            
            return new ForLoopNode
            {
                VariableName = varName.Value,
                StartExpression = startExpr,
                EndExpression = endExpr,
                Body = body
            };
        }

        private WhileNode ParseWhile()
        {
            var condition = ParseExpression();
            SkipNewLines();

            var body = ParseLoopBody();
            Consume(TokenType.End, "Expected 'end' after while loop");

            return new WhileNode { Condition = condition, Body = body };
        }

        private List<StatementNode> ParseLoopBody()
        {
            _loopDepth++;
            var body = ParseStatements(TokenType.End);
            _loopDepth--;
            return body;
        }

        private StatementNode InsideLoop(StatementNode statement, string word)
        {
            if (_loopDepth == 0)
                throw LogAndThrow($"'{word}' outside a loop", Previous().Line);

            return statement;
        }

        private LogNode ParseLog()
        {
            var exprStart = _position;
            var expr = ParseExpression();

            var sb = new System.Text.StringBuilder();
            for (int i = exprStart; i < _position; i++)
                sb.Append(_tokens[i].Value);
            var originalExpr = sb.ToString();

            return new LogNode
            {
                Expression = expr,
                OriginalExpression = originalExpr
            };
        }

        private WaitNode ParseWait()
        {
            var milliseconds = ParseExpression();
            
            return new WaitNode
            {
                Milliseconds = milliseconds
            };
        }
        
        private TerminalCommandNode ParseTerminalCommand(string command)
        {
            var variables = new List<string>();
            var matches = System.Text.RegularExpressions.Regex.Matches(command, @"\{(\w+)\}");
            
            foreach (System.Text.RegularExpressions.Match match in matches)
                variables.Add(match.Groups[1].Value);
            
            return new TerminalCommandNode
            {
                Command = command,
                VariableReferences = variables
            };
        }

        private TerminalCommandNode ParseImplicitTerminalCommand()
        {
            var sb = new System.Text.StringBuilder("~");
            bool needSpace = false;
            
            while (!Check(TokenType.NewLine) && !Check(TokenType.EOF)
                && !Check(TokenType.End) && !Check(TokenType.Else))
            {
                if (needSpace) sb.Append(' ');
                needSpace = true;
                
                if (Check(TokenType.LeftBrace))
                {
                    Advance();
                    var varName = Consume(TokenType.Identifier, "Expected variable name after '{'").Value;
                    Consume(TokenType.RightBrace, "Expected '}'");
                    sb.Append('{').Append(varName).Append('}');
                    needSpace = false;
                }
                else
                {
                    sb.Append(Current().Value);
                    Advance();
                }
            }
            return ParseTerminalCommand(sb.ToString());
        }

        private ExpressionNode ParseExpression()
        {
            EnterNesting();
            var expr = ParseLogicalOr();
            _depth--;
            return expr;
        }

        private ExpressionNode ParseLogicalOr()
        {
            var expr = ParseLogicalAnd();
            while (Check(TokenType.Operator) && Current().Value == "||")
            {
                Advance();
                expr = new BinaryOpNode { Left = expr, Right = ParseLogicalAnd(), Operator = BinaryOperator.Or };
            }
            return expr;
        }

        private ExpressionNode ParseLogicalAnd()
        {
            var expr = ParseComparison();
            while (Check(TokenType.Operator) && Current().Value == "&&")
            {
                Advance();
                expr = new BinaryOpNode { Left = expr, Right = ParseComparison(), Operator = BinaryOperator.And };
            }
            return expr;
        }
        
        private ExpressionNode ParseComparison()
        {
            var expr = ParseAdditive();
            
            if (Check(TokenType.Operator))
            {
                var op = Current().Value;
                if (op == ">" || op == "<" || op == ">=" || op == "<=" || op == "==" || op == "!=")
                {
                    Advance();
                    var right = ParseAdditive();
                    
                    var binaryOp = op switch
                    {
                        ">" => BinaryOperator.Greater,
                        "<" => BinaryOperator.Less,
                        ">=" => BinaryOperator.GreaterOrEqual,
                        "<=" => BinaryOperator.LessOrEqual,
                        "==" => BinaryOperator.Equal,
                        "!=" => BinaryOperator.NotEqual,
                        _ => throw LogAndThrow($"Unknown operator: {op}")
                    };
                    
                    return new BinaryOpNode
                    {
                        Left = expr,
                        Right = right,
                        Operator = binaryOp
                    };
                }
            }
            
            return expr;
        }
        
        private ExpressionNode ParseAdditive()
        {
            var expr = ParseMultiplicative();
            
            while (Check(TokenType.Operator) && (Current().Value == "+" || Current().Value == "-"))
            {
                var op = Current().Value;
                Advance();
                var right = ParseMultiplicative();
                
                expr = new BinaryOpNode
                {
                    Left = expr,
                    Right = right,
                    Operator = op == "+" ? BinaryOperator.Add : BinaryOperator.Subtract
                };
            }
            
            return expr;
        }
        
        private ExpressionNode ParseMultiplicative()
        {
            var expr = ParsePrimary();
            
            while (Check(TokenType.Operator) && (Current().Value == "*" || Current().Value == "/" || Current().Value == "%"))
            {
                var op = Current().Value;
                Advance();
                var right = ParsePrimary();
                
                expr = new BinaryOpNode
                {
                    Left = expr,
                    Right = right,
                    Operator = op == "*" ? BinaryOperator.Multiply : op == "/" ? BinaryOperator.Divide : BinaryOperator.Modulo
                };
            }
            
            return expr;
        }

        private ExpressionNode ParsePrimary()
        {
            EnterNesting();
            var node = ParsePrimaryCore();
            _depth--;
            return node;
        }

        private ExpressionNode ParsePrimaryCore()
        {
            if (Check(TokenType.Operator) && Current().Value == "-")
            {
                Advance();
                return new UnaryOpNode { Operand = ParsePrimary(), Operator = UnaryOperator.Negate };
            }
            
            if (Check(TokenType.Operator) && Current().Value == "!")
            {
                Advance();
                return new UnaryOpNode { Operand = ParsePrimary(), Operator = UnaryOperator.Not };
            }
            
            if (Match(TokenType.LeftBracket))
            {
                var elements = new List<ExpressionNode>();
                if (!Check(TokenType.RightBracket))
                {
                    do
                    {
                        if (elements.Count >= MaxArrayLiteralLength)
                            throw LogAndThrow($"Array literal has more than {MaxArrayLiteralLength} elements");

                        elements.Add(ParseExpression());
                    } while (Match(TokenType.Comma));
                }
                Consume(TokenType.RightBracket, "Expected ']'");
                return new ArrayLiteralNode { Elements = elements };
            }
            
            if (Match(TokenType.Number))
            {
                if (!int.TryParse(Previous().Value, out var number))
                    throw LogAndThrow($"Number is out of range: {Previous().Value}");

                return new LiteralNode { Value = number };
            }

            if (Match(TokenType.Get))
                return new GetInputNode();

            if (Match(TokenType.Send))
            {
                Consume(TokenType.LeftParen, "Expected '(' after 'send'");
                var interactorName = Consume(TokenType.Identifier, "Expected interactor name").Value;
                Consume(TokenType.Comma, "Expected ',' after interactor name");
                var value = ParseExpression();
                Consume(TokenType.RightParen, "Expected ')' after send arguments");
                
                return new SendToInteractorNode
                {
                    InteractorName = interactorName,
                    Value = value
                };
            }

            if (Match(TokenType.Sense))
            {
                Consume(TokenType.LeftParen, "Expected '(' after 'sense'");
                var sensorName = Consume(TokenType.Identifier, "Expected sensor name").Value;
                Consume(TokenType.RightParen, "Expected ')' after sensor name");
                return new SenseNode { SensorName = sensorName };
            }

            if (Match(TokenType.LeftParen))
            {
                var expr = ParseExpression();
                Consume(TokenType.RightParen, "Expected ')' after expression");
                return expr;
            }

            if (Check(TokenType.Identifier))
            {
                var name = Advance().Value;

                if (Match(TokenType.LeftBracket))
                {
                    var index = ParseExpression();
                    Consume(TokenType.RightBracket, "Expected ']'");
                    return new IndexAccessNode { ArrayName = name, Index = index };
                }

                if (Match(TokenType.LeftParen))
                {
                    var args = new List<ExpressionNode>();

                    if (!Check(TokenType.RightParen))
                    {
                        do
                        {
                            if (args.Count >= MaxCallArguments)
                                throw LogAndThrow($"Call has more than {MaxCallArguments} arguments");

                            args.Add(ParseExpression());
                        } while (Match(TokenType.Comma));
                    }

                    Consume(TokenType.RightParen, "Expected ')' after function arguments");

                    return new FunctionCallNode
                    {
                        FunctionName = name,
                        Arguments = args
                    };
                }

                return new VariableNode { Name = name };
            }

            throw LogAndThrow($"Expected expression, got: {Current().Value}");
        }

        private bool Match(params TokenType[] types)
        {
            for (int i = 0; i < types.Length; i++)
            {
                if (Check(types[i]))
                {
                    Advance();
                    return true;
                }
            }
            return false;
        }
        
        private bool Check(TokenType type)
        {
            return Current().Type == type;
        }
        
        private Token Current()
        {
            return _tokens[_position];
        }
        
        private Token Previous()
        {
            return _tokens[_position - 1];
        }
        
        private Token Advance()
        {
            if (!IsAtEnd()) _position++;
            return Previous();
        }
        
        private Token Peek(int offset)
        {
            var pos = _position + offset;
            return pos < _tokens.Count ? _tokens[pos] : null;
        }
        
        private bool IsAtEnd()
        {
            return Current().Type == TokenType.EOF;
        }
        
        private Token Consume(TokenType type, string message)
        {
            if (Check(type)) 
                return Advance();
            
            throw LogAndThrow(message);
        }

        private void SkipNewLines()
        {
            while (Match(TokenType.NewLine)) { }
        }
        
        private RiveParseException LogAndThrow(string message)
        {
            return LogAndThrow(message, _tokens != null && _position < _tokens.Count ? Current().Line : 0);
        }

        private RiveParseException LogAndThrow(string message, int line)
        {
            _logger.LogError($"Line {line}: {message}");
            return new RiveParseException(message, line);
        }

        
    }

    public enum TokenType
    {
        Number, Identifier, Operator,
        LeftParen, RightParen, LeftBrace, RightBrace,
        Equal, Comma, NewLine,
        Int, If, Else, For, To, End, Log, Return, TerminalCommand,
        Wait, Get, Send, Sense,
        Elif, While, Break, Continue,
        EOF,
        LeftBracket, RightBracket
    }

    public class Token
    {
        public TokenType Type { get; }
        public string Value { get; }
        public int Line { get; }

        public Token(TokenType type, string value, int line)
        {
            Type = type;
            Value = value;
            Line = line;
        }
    }
    
    public class RiveParseException : Exception
    {
        public int Line { get; }
        
        public RiveParseException(string message, int line) : base($"Line {line}: {message}")
        {
            Line = line;
        }
    }
}