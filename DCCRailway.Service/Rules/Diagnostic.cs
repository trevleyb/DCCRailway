namespace DCCRailway.Service.Rules;

/// <summary>A position in a rule-book file. Lines and columns start at 1.</summary>
public sealed record SourceSpan(string File, int Line, int Column);

public enum DiagnosticSeverity { Error, Warning }

/// <summary>A problem found in a rule book. Prints as <c>file:line:col: error|warning: message</c>.</summary>
public sealed record Diagnostic(DiagnosticSeverity Severity, SourceSpan At, string Message)
{
    public override string ToString() =>
        $"{At.File}:{At.Line}:{At.Column}: {(Severity == DiagnosticSeverity.Error ? "error" : "warning")}: {Message}";
}
