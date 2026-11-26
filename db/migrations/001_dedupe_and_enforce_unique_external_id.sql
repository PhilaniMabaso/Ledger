/*
  001 — Clean up historical duplicate adjustments, then enforce uniqueness of ExternalAdjustmentId.

  For an existing LedgerDb created before the unique index existed. CREATE UNIQUE INDEX fails
  (error 1505) while duplicates are present, so they must be dealt with first.

  Policy (see SOLUTION.md):
    * Per ExternalAdjustmentId, the FIRST recorded row is kept (lowest RecordedAtUtc, then Id).
      This matches the API's "first write wins" behaviour for retries.
    * Every later row is MOVED (not deleted) to dbo.AdjustmentDuplicatesQuarantine, classified as:
        RETRY    – same customer and amount as the kept row: a double-submit. Safe to discard.
        CONFLICT – different customer or amount: the id was reused for a different adjustment.
                   Needs Finance Ops review; re-submit under a new externalAdjustmentId if genuine.
    * Removing rows changes balances (that is the point: it reverses double-applied credits).
      The report lists the balance impact per customer for sign-off before applying.

  Default is a DRY RUN: reports only, changes nothing. Set @DryRun = 0 to apply.

  Usage:
    sqlcmd -S "(localdb)\MSSQLLocalDB" -d LedgerDb -i db\migrations\001_dedupe_and_enforce_unique_external_id.sql

  Single batch, idempotent: re-running after a successful apply finds nothing to do.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;   -- any error rolls back the whole transaction

DECLARE @DryRun BIT = 1;   -- set to 0 to apply

BEGIN TRANSACTION;

-- While applying, block concurrent writers so no new duplicate can slip in between
-- the analysis below and the CREATE UNIQUE INDEX at the end.
IF @DryRun = 0
    SELECT TOP (0) Id FROM dbo.Adjustments WITH (TABLOCKX, HOLDLOCK);

IF OBJECT_ID(N'tempdb..#Duplicates') IS NOT NULL DROP TABLE #Duplicates;

WITH Ranked AS
(
    SELECT a.Id, a.ExternalAdjustmentId, a.CustomerId, a.Amount,
           ROW_NUMBER()  OVER (PARTITION BY a.ExternalAdjustmentId ORDER BY a.RecordedAtUtc, a.Id) AS Rn,
           FIRST_VALUE(a.Id)         OVER (PARTITION BY a.ExternalAdjustmentId ORDER BY a.RecordedAtUtc, a.Id) AS KeptId,
           FIRST_VALUE(a.CustomerId) OVER (PARTITION BY a.ExternalAdjustmentId ORDER BY a.RecordedAtUtc, a.Id) AS KeptCustomerId,
           FIRST_VALUE(a.Amount)     OVER (PARTITION BY a.ExternalAdjustmentId ORDER BY a.RecordedAtUtc, a.Id) AS KeptAmount
    FROM dbo.Adjustments a
)
SELECT Id, ExternalAdjustmentId, CustomerId, Amount, KeptId,
       CASE WHEN CustomerId = KeptCustomerId AND Amount = KeptAmount THEN 'RETRY' ELSE 'CONFLICT' END AS Classification
INTO #Duplicates
FROM Ranked
WHERE Rn > 1;

-- Report 1: every row that would be quarantined.
SELECT d.Classification, d.KeptId AS KeptAdjustmentId, a.*
FROM #Duplicates d
JOIN dbo.Adjustments a ON a.Id = d.Id
ORDER BY a.ExternalAdjustmentId, a.Id;

-- Report 2: balance impact per customer (amount that will be removed from the ledger).
SELECT CustomerId,
       COUNT(*)                                                   AS RowsRemoved,
       SUM(Amount)                                                AS BalanceReduction,
       SUM(CASE WHEN Classification = 'CONFLICT' THEN 1 ELSE 0 END) AS ConflictsNeedingReview
FROM #Duplicates
GROUP BY CustomerId
ORDER BY CustomerId;

IF @DryRun = 1
BEGIN
    ROLLBACK TRANSACTION;
    PRINT 'DRY RUN: no changes made. Review the reports above, then re-run with @DryRun = 0.';
    RETURN;
END;

IF OBJECT_ID(N'dbo.AdjustmentDuplicatesQuarantine', N'U') IS NULL
    CREATE TABLE dbo.AdjustmentDuplicatesQuarantine
    (
        Id                   BIGINT         NOT NULL CONSTRAINT PK_AdjustmentDuplicatesQuarantine PRIMARY KEY, -- original Adjustments.Id
        ExternalAdjustmentId NVARCHAR(100)  NOT NULL,
        CustomerId           NVARCHAR(50)   NOT NULL,
        Amount               DECIMAL(19,2)  NOT NULL,
        Reason               NVARCHAR(200)  NOT NULL,
        Notes                NVARCHAR(1000) NULL,
        OccurredAtUtc        DATETIME2(3)   NOT NULL,
        RecordedAtUtc        DATETIME2(3)   NOT NULL,
        KeptAdjustmentId     BIGINT         NOT NULL,
        Classification       VARCHAR(10)    NOT NULL,
        QuarantinedAtUtc     DATETIME2(3)   NOT NULL CONSTRAINT DF_AdjustmentDuplicatesQuarantine_At DEFAULT SYSUTCDATETIME()
    );

DELETE a
OUTPUT deleted.Id, deleted.ExternalAdjustmentId, deleted.CustomerId, deleted.Amount, deleted.Reason, deleted.Notes,
       deleted.OccurredAtUtc, deleted.RecordedAtUtc, d.KeptId, d.Classification
INTO dbo.AdjustmentDuplicatesQuarantine
     (Id, ExternalAdjustmentId, CustomerId, Amount, Reason, Notes, OccurredAtUtc, RecordedAtUtc, KeptAdjustmentId, Classification)
FROM dbo.Adjustments a
JOIN #Duplicates d ON d.Id = a.Id;

PRINT CONCAT('Quarantined ', @@ROWCOUNT, ' duplicate row(s).');

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Adjustments_ExternalAdjustmentId'
                                           AND object_id = OBJECT_ID(N'dbo.Adjustments'))
    CREATE UNIQUE INDEX UX_Adjustments_ExternalAdjustmentId ON dbo.Adjustments (ExternalAdjustmentId);

COMMIT TRANSACTION;
PRINT 'Unique index UX_Adjustments_ExternalAdjustmentId is in place.';
