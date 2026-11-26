-- Ledger database schema. Idempotent: safe to run repeatedly.
-- Usage (LocalDB):
--   sqllocaldb start MSSQLLocalDB
--   sqlcmd -S "(localdb)\MSSQLLocalDB" -i db\schema.sql

IF DB_ID(N'LedgerDb') IS NULL
    CREATE DATABASE LedgerDb;
GO

USE LedgerDb;
GO

IF OBJECT_ID(N'dbo.Adjustments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Adjustments
    (
        Id                   BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Adjustments PRIMARY KEY,
        ExternalAdjustmentId NVARCHAR(100)  NOT NULL,
        CustomerId           NVARCHAR(50)   NOT NULL,
        Amount               DECIMAL(19,2)  NOT NULL,  -- exact money, 2 fractional digits
        Reason               NVARCHAR(200)  NOT NULL,
        Notes                NVARCHAR(1000) NULL,
        OccurredAtUtc        DATETIME2(3)   NOT NULL,  -- when the event happened (UTC)
        RecordedAtUtc        DATETIME2(3)   NOT NULL CONSTRAINT DF_Adjustments_RecordedAtUtc DEFAULT SYSUTCDATETIME()
    );
END
GO

-- Task 2: the database is the single source of truth for idempotency.
-- A unique index makes a second insert for the same ExternalAdjustmentId impossible,
-- regardless of how many app instances / threads race.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Adjustments_ExternalAdjustmentId')
    CREATE UNIQUE INDEX UX_Adjustments_ExternalAdjustmentId
        ON dbo.Adjustments (ExternalAdjustmentId);
GO

-- Balance + recent-history lookups by customer.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Adjustments_CustomerId')
    CREATE INDEX IX_Adjustments_CustomerId
        ON dbo.Adjustments (CustomerId, OccurredAtUtc DESC)
        INCLUDE (Amount);
GO
