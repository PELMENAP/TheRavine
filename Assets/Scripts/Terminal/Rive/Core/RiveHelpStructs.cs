using System.Collections.Generic;

namespace TheRavine.Base
{

    public enum ValueType
    {
        Int,
        Qbit
    }
    public abstract class AstNode
    {
        public int Line { get; set; }
    }
    public abstract class ExpressionNode : AstNode { }

    public class LiteralNode : ExpressionNode
    {
        public int Value { get; set; }
    }

    public class VariableNode : ExpressionNode
    {
        public string Name { get; set; }
    }

    public class BinaryOpNode : ExpressionNode
    {
        public ExpressionNode Left { get; set; }
        public ExpressionNode Right { get; set; }
        public BinaryOperator Operator { get; set; }
    }

    public enum BinaryOperator
    {
        Add, Subtract, Multiply, Divide, Modulo,
        Greater, Less, GreaterOrEqual, LessOrEqual, Equal, NotEqual,
        And, Or 
    }

    public class FunctionCallNode : ExpressionNode
    {
        public string FunctionName { get; set; }
        public List<ExpressionNode> Arguments { get; set; } = new();
    }

    public class GetInputNode : ExpressionNode { }

    public class SendToInteractorNode : ExpressionNode
    {
        public string InteractorName { get; set; }
        public ExpressionNode Value { get; set; }
    }

    public class SenseNode : ExpressionNode
    {
        public string SensorName { get; set; }
    }

    public abstract class StatementNode : AstNode { }

    public class VariableDeclarationNode : StatementNode
    {
        public string Name { get; set; }
        public ExpressionNode InitialValue { get; set; }
    }

    public class AssignmentNode : StatementNode
    {
        public string VariableName { get; set; }
        public ExpressionNode Value { get; set; }
    }

    public class ReturnNode : StatementNode
    {
        public ExpressionNode Value { get; set; }
    }

    public class IfNode : StatementNode
    {
        public ExpressionNode Condition { get; set; }
        public List<StatementNode> ThenBlock { get; set; } = new();
        public List<StatementNode> ElseBlock { get; set; } = new();
    }

    public class ForLoopNode : StatementNode
    {
        public string VariableName { get; set; }
        public ExpressionNode StartExpression { get; set; }
        public ExpressionNode EndExpression { get; set; }
        public List<StatementNode> Body { get; set; } = new();
    }

    public class WhileNode : StatementNode
    {
        public ExpressionNode Condition { get; set; }
        public List<StatementNode> Body { get; set; } = new();
    }

    public class BreakNode : StatementNode { }

    public class ContinueNode : StatementNode { }

    public class TerminalCommandNode : StatementNode
    {
        public string Command { get; set; }
        public List<string> VariableReferences { get; set; } = new();
    }

    public class LogNode : StatementNode
    {
        public ExpressionNode Expression { get; set; }
        public string OriginalExpression { get; set; }
    }

    public class WaitNode : StatementNode
    {
        public ExpressionNode Milliseconds { get; set; }
    }

    public class ProgramNode : AstNode
    {
        public string Name { get; set; }
        public List<string> Parameters { get; set; } = new();
        public List<StatementNode> Statements { get; set; } = new();
    }

    public enum UnaryOperator { Negate, Not }

    public class UnaryOpNode : ExpressionNode
    {
        public ExpressionNode Operand { get; set; }
        public UnaryOperator Operator { get; set; }
    }

    public class ExpressionStatementNode : StatementNode
    {
        public ExpressionNode Expression { get; set; }
    }

    public class ArrayLiteralNode : ExpressionNode
    {
        public List<ExpressionNode> Elements { get; set; } = new();
    }

    public class IndexAccessNode : ExpressionNode
    {
        public string ArrayName { get; set; }
        public ExpressionNode Index { get; set; }
    }

    public class IndexAssignNode : StatementNode
    {
        public string ArrayName { get; set; }
        public ExpressionNode Index { get; set; }
        public ExpressionNode Value { get; set; }
    }
}