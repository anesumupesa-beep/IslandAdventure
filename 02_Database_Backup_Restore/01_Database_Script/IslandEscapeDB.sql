-- ============================================================
-- Island Escape Adventures - Database Setup Script
-- Run this in SQL Server Management Studio (SSMS)
-- against your local SQL Server 2019 instance
-- ============================================================

USE master;
GO

-- Create database (drop if exists for clean setup)
IF EXISTS (SELECT name FROM sys.databases WHERE name = 'IslandEscapeDB')
BEGIN
    ALTER DATABASE IslandEscapeDB SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE IslandEscapeDB;
END
GO

CREATE DATABASE IslandEscapeDB;
GO

USE IslandEscapeDB;
GO

-- ============================================================
-- TABLE: Users
-- ============================================================
CREATE TABLE Users (
    UserID                    INT IDENTITY(1,1) PRIMARY KEY,
    FullName                  NVARCHAR(100)  NOT NULL,
    Email                     NVARCHAR(150)  NOT NULL UNIQUE,
    PasswordHash              NVARCHAR(256)  NOT NULL,
    Phone                     NVARCHAR(20)   NULL,
    Address                   NVARCHAR(250)  NULL,
    Role                      NVARCHAR(20)   NOT NULL DEFAULT 'Customer', -- 'Customer' or 'Admin'
    IsActive                  BIT            NOT NULL DEFAULT 1,
    MustChangePassword        BIT            NOT NULL DEFAULT 0,
    FailedLoginCount          INT            NOT NULL DEFAULT 0,
    FailedLoginWindowStartUtc DATETIME       NULL,
    LockoutEndUtc             DATETIME       NULL,
    ActiveSessionToken        NVARCHAR(64)   NULL,
    DateRegistered            DATETIME       NOT NULL DEFAULT GETDATE()
);
GO

-- ============================================================
-- TABLE: Packages
-- ============================================================
CREATE TABLE Packages (
    PackageID    INT IDENTITY(1,1) PRIMARY KEY,
    Name         NVARCHAR(150)  NOT NULL,
    Description  NVARCHAR(1000) NOT NULL,
    Price        DECIMAL(10,2)  NOT NULL,
    Category     NVARCHAR(50)   NOT NULL, -- Hotels, Dining, Airport Transfer, Excursions, Sea Activities
    ImageURL     NVARCHAR(300)  NOT NULL DEFAULT 'images/default-package.jpg',
    IsAvailable  BIT            NOT NULL DEFAULT 1,
    DateAdded    DATETIME       NOT NULL DEFAULT GETDATE()
);
GO

-- ============================================================
-- TABLE: Cart
-- ============================================================
CREATE TABLE Cart (
    CartID       INT IDENTITY(1,1) PRIMARY KEY,
    UserID       INT            NOT NULL REFERENCES Users(UserID),
    PackageID    INT            NOT NULL REFERENCES Packages(PackageID),
    Quantity     INT            NOT NULL DEFAULT 1,
    DateAdded    DATETIME       NOT NULL DEFAULT GETDATE()
);
GO

-- ============================================================
-- TABLE: Orders
-- ============================================================
CREATE TABLE Orders (
    OrderID        INT IDENTITY(1,1) PRIMARY KEY,
    UserID         INT            NOT NULL REFERENCES Users(UserID),
    OrderDate      DATETIME       NOT NULL DEFAULT GETDATE(),
    TotalAmount    DECIMAL(10,2)  NOT NULL CONSTRAINT CK_Orders_TotalAmount_Positive CHECK (TotalAmount > 0),
    PaymentStatus  NVARCHAR(20)   NOT NULL DEFAULT 'Paid', -- 'Paid', 'Pending'
    CardLastFour   NVARCHAR(4)    NULL
);
GO

-- ============================================================
-- TABLE: OrderItems
-- ============================================================
CREATE TABLE OrderItems (
    OrderItemID  INT IDENTITY(1,1) PRIMARY KEY,
    OrderID      INT            NOT NULL REFERENCES Orders(OrderID),
    PackageID    INT            NOT NULL REFERENCES Packages(PackageID),
    Quantity     INT            NOT NULL CONSTRAINT CK_OrderItems_Quantity_Bounds CHECK (Quantity BETWEEN 1 AND 20),
    UnitPrice    DECIMAL(10,2)  NOT NULL CONSTRAINT CK_OrderItems_UnitPrice_NonNegative CHECK (UnitPrice >= 0)
);
GO

-- ============================================================
-- TABLE: ContactQueries
-- ============================================================
CREATE TABLE ContactQueries (
    QueryID        INT IDENTITY(1,1) PRIMARY KEY,
    Name           NVARCHAR(100)  NOT NULL,
    Email          NVARCHAR(150)  NOT NULL,
    Subject        NVARCHAR(200)  NOT NULL,
    Message        NVARCHAR(2000) NOT NULL,
    DateSubmitted  DATETIME       NOT NULL DEFAULT GETDATE(),
    IsResolved     BIT            NOT NULL DEFAULT 0
);
GO

-- ============================================================
-- TABLE: PasswordResetTokens (V01 - Single-use out-of-band reset tokens)
-- ============================================================
CREATE TABLE PasswordResetTokens (
    TokenID       INT IDENTITY(1,1) PRIMARY KEY,
    UserID        INT           NOT NULL REFERENCES Users(UserID),
    TokenHash     NVARCHAR(64)  NOT NULL UNIQUE,
    CreatedAtUtc  DATETIME      NOT NULL DEFAULT GETUTCDATE(),
    ExpiresAtUtc  DATETIME      NOT NULL,
    UsedAtUtc     DATETIME      NULL,
    RequestIP     NVARCHAR(45)  NULL
);
GO

-- ============================================================
-- TABLE: SecurityAuditLog (V12 - Persistent security event trail)
-- ============================================================
CREATE TABLE SecurityAuditLog (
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
GO

-- ============================================================
-- SEED DATA: Users
-- Passwords stored using salted PBKDF2-HMAC-SHA256 (100,000 iterations).
-- Plaintext credentials are never stored in scripts or comments (V02/V04).
-- Initial administrator account enforces MustChangePassword = 1 on first login.
-- ============================================================
INSERT INTO Users (FullName, Email, PasswordHash, Phone, Address, Role, IsActive, MustChangePassword)
VALUES
(
    'Admin User',
    'admin@islandescape.mu',
    'PBKDF2$SHA256$100000$HNS1Xm3JhQJbLir0N8ZeAw==$wqqYrD74t1Cg3k+Uwo04nsUYVJYfSZHj9yzbHiC6egw=',
    '+230 5900 0001',
    'Port Louis, Mauritius',
    'Admin',
    1,
    1
),
(
    'Jean-Paul Laborde',
    'jp.laborde@gmail.com',
    'PBKDF2$SHA256$100000$OA2cYaxhqiHso8h89+sJfA==$m+LpUbVbVD9JQd2fFMIAm43wmAZUHXQbaYiyGObR688=',
    '+230 5912 3456',
    '14 Rue Desforges, Curepipe, Mauritius',
    'Customer',
    1,
    0
);
GO

-- ============================================================
-- SEED DATA: Packages (10 packages across 5 categories)
-- ============================================================
INSERT INTO Packages (Name, Description, Price, Category, ImageURL, IsAvailable)
VALUES
-- Hotels (2)
(
    'Le Morne Beach Resort',
    'Indulge in luxury at our sea-view rooms overlooking the stunning Le Morne peninsula. Includes daily breakfast, pool access, and a welcome cocktail. Perfect for a romantic getaway or family holiday.',
    8500.00,
    'Hotels',
    'images/packages/hotel-lemorne.jpg',
    1
),
(
    'Tamarin Bay Boutique Hotel',
    'A charming boutique hotel nestled in the hills above Tamarin Bay. Enjoy garden suites with private terraces, a swimming pool, and easy access to the famous surf spot. Includes breakfast.',
    4200.00,
    'Hotels',
    'images/packages/hotel-tamarin.jpg',
    1
),
-- Dining (2)
(
    'Sunset Terrace - 3-Course Dinner for 2',
    'Experience fine dining at Sunset Terrace restaurant with breathtaking views of the Indian Ocean. Your 3-course dinner includes a starter, main course, and dessert with a complimentary bottle of wine.',
    2800.00,
    'Dining',
    'images/packages/dining-sunset.jpg',
    1
),
(
    'Creole Night Experience',
    'Immerse yourself in authentic Mauritian culture with a traditional Creole dinner and live sega music performance. Enjoy local dishes like dholl puri, rougaille, and gateau piments in a festive atmosphere.',
    1500.00,
    'Dining',
    'images/packages/dining-creole.jpg',
    1
),
-- Airport Transfer (2)
(
    'Private Airport Transfer (up to 4 pax)',
    'Travel in comfort from Sir Seewoosagur Ramgoolam International Airport to your hotel in an air-conditioned private vehicle. Available 24/7, meet-and-greet service included. Covers any destination on the island.',
    1200.00,
    'Airport Transfer',
    'images/packages/transfer-private.jpg',
    1
),
(
    'Shared Shuttle - Airport to Grand Baie',
    'Affordable shared shuttle service from the airport directly to Grand Baie. Runs on schedule, comfortable minibus with luggage space. Ideal for solo travellers and couples on a budget.',
    450.00,
    'Airport Transfer',
    'images/packages/transfer-shuttle.jpg',
    1
),
-- Excursions (2)
(
    'Chamarel 7 Coloured Earth & Waterfall Tour',
    'Discover the magical Chamarel coloured earth and the stunning 100m waterfall. Your guided full-day tour includes transport, entrance fees, and a traditional lunch at a local restaurant.',
    1800.00,
    'Excursions',
    'images/packages/excursion-chamarel.jpg',
    1
),
(
    'Black River Gorges Hiking Experience',
    'Explore Mauritius'' largest national park on a guided full-day hike through lush rainforest. Spot rare endemic birds, giant tortoises, and breathtaking viewpoints. Transport and packed lunch included.',
    950.00,
    'Excursions',
    'images/packages/excursion-hiking.jpg',
    1
),
-- Sea Activities (2)
(
    'Catamaran Cruise & Snorkelling - North Coast',
    'Sail the crystal-clear waters of the north coast aboard a luxury catamaran. Enjoy snorkelling at two reef sites, a freshly prepared BBQ lunch on board, and stops at stunning sandbanks.',
    2500.00,
    'Sea Activities',
    'images/packages/sea-catamaran.jpg',
    1
),
(
    'Dolphin Watching & Swimming - Tamarin Bay',
    'An unforgettable sunrise experience swimming with wild dolphins in Tamarin Bay. Includes boat trip, snorkelling equipment, light refreshments, and an expert marine guide.',
    1750.00,
    'Sea Activities',
    'images/packages/sea-dolphins.jpg',
    1
);
GO

-- ============================================================
-- SEED DATA: Sample Order (for purchase history demo)
-- ============================================================
INSERT INTO Orders (UserID, OrderDate, TotalAmount, PaymentStatus, CardLastFour)
VALUES (2, DATEADD(DAY, -10, GETDATE()), 4250.00, 'Paid', '4242');

INSERT INTO OrderItems (OrderID, PackageID, Quantity, UnitPrice)
VALUES
(1, 9, 1, 2500.00),  -- Catamaran Cruise
(1, 6, 2, 450.00);   -- 2x Shuttle
GO

-- ============================================================
-- VERIFY
-- ============================================================
SELECT 'Users'     AS [Table], COUNT(*) AS [Rows] FROM Users
UNION ALL
SELECT 'Packages',  COUNT(*) FROM Packages
UNION ALL
SELECT 'Orders',    COUNT(*) FROM Orders
UNION ALL
SELECT 'OrderItems',COUNT(*) FROM OrderItems;
GO

PRINT 'IslandEscapeDB setup complete.';
GO
