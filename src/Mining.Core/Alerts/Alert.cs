namespace Mining.Core.Alerts;

public enum AlertKind { TargetFound, QualityHit, CannotMine, CanMine }

/// <summary>Speech is the text to speak, or null when the alert is sound-only.</summary>
public sealed record Alert(AlertKind Kind, string Text, string? Speech);
