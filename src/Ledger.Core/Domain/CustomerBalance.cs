namespace Ledger.Core.Domain;

public sealed record CustomerBalance(string CustomerId, decimal Balance, DateTime AsOfUtc);
