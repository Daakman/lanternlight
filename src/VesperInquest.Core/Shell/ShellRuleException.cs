namespace VesperInquest.Core;

/// <summary>Expected shell guard-clause rejection, such as an action that is
/// unavailable in the current phase or an illegal state transition.</summary>
public sealed class ShellRuleException : InvalidOperationException
{
    public string Code { get; }
    public ShellRuleException(string code, string message) : base(message) => Code = code;
}
