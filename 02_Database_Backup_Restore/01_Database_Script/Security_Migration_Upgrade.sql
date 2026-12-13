-- ============================================================
-- Island Escape Adventures - Non-Destructive Security Upgrade
-- Upgrades an existing IslandEscapeDB instance in-place for
-- V01, V02, V03, V04, V05, V06, V12, and V14 without dropping data.
-- ============================================================

USE IslandEscapeDB;
GO

-- 1. Add V02 / V03 / V06 security columns to Users if missing
IF COL_LENGTH('dbo.Users', 'MustChangePassword') IS NULL
    ALTER TABLE dbo.Users ADD MustChangePassword BIT NOT NULL CONSTRAINT DF_Users_MustChangePassword DEFAULT 0;

IF COL_LENGTH('dbo.Users', 'FailedLoginCount') IS NULL
    ALTER TABLE dbo.Users ADD FailedLoginCount INT NOT NULL CONSTRAINT DF_Users_FailedLoginCount DEFAULT 0;

IF COL_LENGTH('dbo.Users', 'FailedLoginWindowStartUtc') IS NULL
    ALTER TABLE dbo.Users ADD FailedLoginWindowStartUtc DATETIME NULL;

IF COL_LENGTH('dbo.Users', 'LockoutEndUtc') IS NULL
    ALTER TABLE dbo.Users ADD LockoutEndUtc DATETIME NULL;

IF COL_LENGTH('dbo.Users', 'ActiveSessionToken') IS NULL
    ALTER TABLE dbo.Users ADD ActiveSessionToken NVARCHAR(64) NULL;
GO

-- 2. Ensure PasswordResetTokens table exists (V01)
IF OBJECT_ID('dbo.PasswordResetTokens', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.PasswordResetTokens (
        TokenID       INT IDENTITY(1,1) PRIMARY KEY,
        UserID        INT           NOT NULL REFERENCES dbo.Users(UserID),
        TokenHash     NVARCHAR(64)  NOT NULL UNIQUE,
        CreatedAtUtc  DATETIME      NOT NULL DEFAULT GETUTCDATE(),
        ExpiresAtUtc  DATETIME      NOT NULL,
        UsedAtUtc     DATETIME      NULL,
        RequestIP     NVARCHAR(45)  NULL
    );
END
GO

-- 3. Ensure SecurityAuditLog table exists (V12)
IF OBJECT_ID('dbo.SecurityAuditLog', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SecurityAuditLog (
        AuditID       INT IDENTITY(1,1) PRIMARY KEY,
        EventTimeUtc  DATETIME       NOT NULL DEFAULT GETUTCDATE(),
        EventType     NVARCHAR(50)   NOT NULL,
        Outcome       NVARCHAR(20)   NOT NULL,
        UserID        INT            NULL,
        ActorEmail    NVARCHAR(150)  NULL,
        IPAddress     NVARCHAR(45)   NULL,
        PagePath      NVARCHAR(260)  NULL,
        Details       NVARCHAR(1000) NULL
    );
END
GO

-- 4. Add V05 positive amount / quantity CHECK constraints if missing
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Orders_TotalAmount_Positive')
    ALTER TABLE dbo.Orders WITH NOCHECK ADD CONSTRAINT CK_Orders_TotalAmount_Positive CHECK (TotalAmount > 0);

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_OrderItems_Quantity_Bounds')
    ALTER TABLE dbo.OrderItems WITH NOCHECK ADD CONSTRAINT CK_OrderItems_Quantity_Bounds CHECK (Quantity BETWEEN 1 AND 20);

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_OrderItems_UnitPrice_NonNegative')
    ALTER TABLE dbo.OrderItems WITH NOCHECK ADD CONSTRAINT CK_OrderItems_UnitPrice_NonNegative CHECK (UnitPrice >= 0);
GO

-- 5. Upgrade known legacy unsalted SHA-256 seed hashes to PBKDF2-SHA256 (V02/V04)
UPDATE dbo.Users
SET PasswordHash = 'PBKDF2$SHA256$100000$HNS1Xm3JhQJbLir0N8ZeAw==$wqqYrD74t1Cg3k+Uwo04nsUYVJYfSZHj9yzbHiC6egw=',
    MustChangePassword = 1,
    ActiveSessionToken = NULL
WHERE Email = 'admin@islandescape.mu'
  AND PasswordHash NOT LIKE 'PBKDF2$%';

UPDATE dbo.Users
SET PasswordHash = 'PBKDF2$SHA256$100000$OA2cYaxhqiHso8h89+sJfA==$m+LpUbVbVD9JQd2fFMIAm43wmAZUHXQbaYiyGObR688=',
    ActiveSessionToken = NULL
WHERE Email = 'jp.laborde@gmail.com'
  AND PasswordHash NOT LIKE 'PBKDF2$%';
GO

PRINT 'Security migration complete.';
GO
