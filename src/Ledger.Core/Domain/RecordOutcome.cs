namespace Ledger.Core.Domain;

public enum RecordStatus
{
    Created,

    AlreadyRecorded,

    Conflict
}

public sealed record RecordOutcome(RecordStatus Status, Adjustment Adjustment);
