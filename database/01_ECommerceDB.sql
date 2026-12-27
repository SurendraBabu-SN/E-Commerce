/* =====================================================================
   E-COMMERCE DATABASE - Microsoft SQL Server 2016 or later
   Creates database ECommerceDB, 15 tables, and 5 sample rows in each.

   HOW TO RUN : Open in SSMS and press F5.
   SAFETY     : The script stops if ECommerceDB already has tables.
                It never drops anything.
   START AGAIN: Run these two lines yourself. They DELETE ALL DATA.
                  USE master;
                  DROP DATABASE ECommerceDB;

   FLOW
     Buying : Suppliers -> PurchaseOrders -> PurchaseOrderItems -> Products
     Selling: Customers -> SalesOrders -> SalesOrderItems -> Invoices
              -> Payments -> BillCumReceipts
     After  : SalesOrders -> Deliveries,  SalesOrderItems -> Returns
     Money  : Transactions records every amount coming in or going out

   Prices do not include GST. GST rates, HSN codes and GSTINs are samples.
   The selling company is assumed to be in Karnataka, so:
     customer in Karnataka  = CGST + SGST
     customer outside       = IGST
   ===================================================================== */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO

IF DB_ID(N'ECommerceDB') IS NULL
    CREATE DATABASE ECommerceDB;
GO

USE ECommerceDB;
GO

-- Stop here if we are in the wrong database, or if tables already exist
IF DB_NAME() <> N'ECommerceDB'
BEGIN
    RAISERROR(N'Could not switch to ECommerceDB. Script stopped.', 16, 1);
    SET NOEXEC ON;
END
ELSE IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)
BEGIN
    RAISERROR(N'ECommerceDB already has tables. Script stopped, nothing changed.', 16, 1);
    SET NOEXEC ON;
END
GO

/* =====================================================================
   PART 1 - TABLES (parent tables first)
   ===================================================================== */

-- 1. ROLES ------------------------------------------------------------
CREATE TABLE dbo.Roles
(
    RoleID       INT IDENTITY(1,1) NOT NULL,
    RoleName     NVARCHAR(50)      NOT NULL,
    Description  NVARCHAR(200)     NULL,
    IsActive     BIT               NOT NULL CONSTRAINT DF_Roles_IsActive DEFAULT (1),
    CreatedDate  DATETIME2(0)      NOT NULL CONSTRAINT DF_Roles_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_Roles PRIMARY KEY (RoleID),
    CONSTRAINT UQ_Roles_RoleName UNIQUE (RoleName)
);
GO

-- 2. USERS (everyone who can log in) ----------------------------------
CREATE TABLE dbo.Users
(
    UserID         INT IDENTITY(1,1) NOT NULL,
    RoleID         INT               NOT NULL,
    UserName       NVARCHAR(50)      NOT NULL,
    Email          NVARCHAR(150)     NOT NULL,
    PasswordHash   VARCHAR(255)      NOT NULL,   -- never store a plain password
    FullName       NVARCHAR(100)     NOT NULL,
    Phone          VARCHAR(15)       NULL,
    IsActive       BIT               NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT (1),
    LastLoginDate  DATETIME2(0)      NULL,
    CreatedDate    DATETIME2(0)      NOT NULL CONSTRAINT DF_Users_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_Users PRIMARY KEY (UserID),
    CONSTRAINT UQ_Users_UserName UNIQUE (UserName),
    CONSTRAINT UQ_Users_Email UNIQUE (Email),
    CONSTRAINT FK_Users_Roles FOREIGN KEY (RoleID) REFERENCES dbo.Roles (RoleID)
);
GO

-- 3. SUPPLIERS / MERCHANTS --------------------------------------------
CREATE TABLE dbo.Suppliers
(
    SupplierID     INT IDENTITY(1,1) NOT NULL,
    UserID         INT               NULL,       -- filled only if the supplier has a login
    SupplierName   NVARCHAR(150)     NOT NULL,
    ContactPerson  NVARCHAR(100)     NULL,
    Email          NVARCHAR(150)     NULL,
    Phone          VARCHAR(15)       NOT NULL,
    GSTIN          CHAR(15)          NULL,
    AddressLine    NVARCHAR(250)     NOT NULL,
    City           NVARCHAR(80)      NOT NULL,
    StateName      NVARCHAR(80)      NOT NULL,
    PinCode        VARCHAR(10)       NOT NULL,
    IsActive       BIT               NOT NULL CONSTRAINT DF_Suppliers_IsActive DEFAULT (1),
    CreatedDate    DATETIME2(0)      NOT NULL CONSTRAINT DF_Suppliers_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_Suppliers PRIMARY KEY (SupplierID),
    CONSTRAINT FK_Suppliers_Users FOREIGN KEY (UserID) REFERENCES dbo.Users (UserID)
);
GO

-- 4. CUSTOMERS / BUYERS -----------------------------------------------
CREATE TABLE dbo.Customers
(
    CustomerID    INT IDENTITY(1,1) NOT NULL,
    UserID        INT               NULL,        -- empty for guest checkout
    CustomerName  NVARCHAR(150)     NOT NULL,
    Email         NVARCHAR(150)     NULL,
    Phone         VARCHAR(15)       NOT NULL,
    AddressLine   NVARCHAR(250)     NOT NULL,
    City          NVARCHAR(80)      NOT NULL,
    StateName     NVARCHAR(80)      NOT NULL,
    PinCode       VARCHAR(10)       NOT NULL,
    IsActive      BIT               NOT NULL CONSTRAINT DF_Customers_IsActive DEFAULT (1),
    CreatedDate   DATETIME2(0)      NOT NULL CONSTRAINT DF_Customers_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_Customers PRIMARY KEY (CustomerID),
    CONSTRAINT FK_Customers_Users FOREIGN KEY (UserID) REFERENCES dbo.Users (UserID)
);
GO

-- 5. PRODUCTS ---------------------------------------------------------
CREATE TABLE dbo.Products
(
    ProductID      INT IDENTITY(1,1) NOT NULL,
    SupplierID     INT               NOT NULL,   -- main supplier
    SKU            VARCHAR(30)       NOT NULL,
    ProductName    NVARCHAR(150)     NOT NULL,
    Category       NVARCHAR(80)      NOT NULL,
    Description    NVARCHAR(500)     NULL,
    HSNCode        VARCHAR(8)        NULL,
    CostPrice      DECIMAL(12,2)     NOT NULL,
    SellingPrice   DECIMAL(12,2)     NOT NULL,
    GSTPercent     DECIMAL(5,2)      NOT NULL,
    StockQuantity  INT               NOT NULL CONSTRAINT DF_Products_Stock DEFAULT (0),
    ReorderLevel   INT               NOT NULL CONSTRAINT DF_Products_Reorder DEFAULT (10),
    IsActive       BIT               NOT NULL CONSTRAINT DF_Products_IsActive DEFAULT (1),
    CreatedDate    DATETIME2(0)      NOT NULL CONSTRAINT DF_Products_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_Products PRIMARY KEY (ProductID),
    CONSTRAINT UQ_Products_SKU UNIQUE (SKU),
    CONSTRAINT FK_Products_Suppliers FOREIGN KEY (SupplierID) REFERENCES dbo.Suppliers (SupplierID),
    CONSTRAINT CK_Products_Price CHECK (CostPrice >= 0 AND SellingPrice >= 0),
    CONSTRAINT CK_Products_GST CHECK (GSTPercent BETWEEN 0 AND 100),
    CONSTRAINT CK_Products_Stock CHECK (StockQuantity >= 0)
);
GO

-- 6. PURCHASE ORDERS (we buy from a supplier) -------------------------
CREATE TABLE dbo.PurchaseOrders
(
    PurchaseOrderID  INT IDENTITY(1,1) NOT NULL,
    PONumber         VARCHAR(20)       NOT NULL,
    SupplierID       INT               NOT NULL,
    CreatedByUserID  INT               NOT NULL,
    OrderDate        DATETIME2(0)      NOT NULL CONSTRAINT DF_PO_OrderDate DEFAULT (SYSDATETIME()),
    ExpectedDate     DATE              NULL,
    SubTotal         DECIMAL(12,2)     NOT NULL,
    TaxAmount        DECIMAL(12,2)     NOT NULL,
    TotalAmount      AS CONVERT(DECIMAL(13,2), SubTotal + TaxAmount) PERSISTED,
    Status           VARCHAR(20)       NOT NULL CONSTRAINT DF_PO_Status DEFAULT ('Ordered'),
    CONSTRAINT PK_PurchaseOrders PRIMARY KEY (PurchaseOrderID),
    CONSTRAINT UQ_PurchaseOrders_PONumber UNIQUE (PONumber),
    CONSTRAINT FK_PO_Suppliers FOREIGN KEY (SupplierID) REFERENCES dbo.Suppliers (SupplierID),
    CONSTRAINT FK_PO_Users FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users (UserID),
    CONSTRAINT CK_PO_Amounts CHECK (SubTotal >= 0 AND TaxAmount >= 0),
    CONSTRAINT CK_PO_Status CHECK (Status IN ('Draft','Ordered','PartReceived','Received','Cancelled'))
);
GO

-- 6a. PURCHASE ORDER ITEMS (products inside each purchase order) ------
CREATE TABLE dbo.PurchaseOrderItems
(
    PurchaseOrderItemID  INT IDENTITY(1,1) NOT NULL,
    PurchaseOrderID      INT               NOT NULL,
    ProductID            INT               NOT NULL,
    Quantity             INT               NOT NULL,
    ReceivedQuantity     INT               NOT NULL CONSTRAINT DF_POItems_Received DEFAULT (0),
    UnitCost             DECIMAL(12,2)     NOT NULL,   -- cost on the day of the order
    GSTPercent           DECIMAL(5,2)      NOT NULL,
    TaxableAmount        AS CONVERT(DECIMAL(12,2), Quantity * UnitCost) PERSISTED,
    TaxAmount            AS CONVERT(DECIMAL(12,2), ROUND(Quantity * UnitCost * GSTPercent / 100, 2)) PERSISTED,
    CONSTRAINT PK_PurchaseOrderItems PRIMARY KEY (PurchaseOrderItemID),
    CONSTRAINT UQ_POItems_Order_Product UNIQUE (PurchaseOrderID, ProductID),
    CONSTRAINT FK_POItems_PO FOREIGN KEY (PurchaseOrderID) REFERENCES dbo.PurchaseOrders (PurchaseOrderID),
    CONSTRAINT FK_POItems_Products FOREIGN KEY (ProductID) REFERENCES dbo.Products (ProductID),
    CONSTRAINT CK_POItems_Qty CHECK (Quantity > 0 AND ReceivedQuantity BETWEEN 0 AND Quantity),
    CONSTRAINT CK_POItems_Cost CHECK (UnitCost >= 0 AND GSTPercent BETWEEN 0 AND 100)
);
GO

-- 7. SALES ORDERS (a customer buys from us) ---------------------------
CREATE TABLE dbo.SalesOrders
(
    SalesOrderID  INT IDENTITY(1,1) NOT NULL,
    OrderNumber   VARCHAR(20)       NOT NULL,
    CustomerID    INT               NOT NULL,
    OrderDate     DATETIME2(0)      NOT NULL CONSTRAINT DF_SO_OrderDate DEFAULT (SYSDATETIME()),
    SubTotal      DECIMAL(12,2)     NOT NULL,   -- after discount, before GST
    TaxAmount     DECIMAL(12,2)     NOT NULL,
    TotalAmount   AS CONVERT(DECIMAL(13,2), SubTotal + TaxAmount) PERSISTED,
    Status        VARCHAR(20)       NOT NULL CONSTRAINT DF_SO_Status DEFAULT ('Placed'),
    CONSTRAINT PK_SalesOrders PRIMARY KEY (SalesOrderID),
    CONSTRAINT UQ_SalesOrders_OrderNumber UNIQUE (OrderNumber),
    CONSTRAINT FK_SO_Customers FOREIGN KEY (CustomerID) REFERENCES dbo.Customers (CustomerID),
    CONSTRAINT CK_SO_Amounts CHECK (SubTotal >= 0 AND TaxAmount >= 0),
    CONSTRAINT CK_SO_Status CHECK (Status IN ('Placed','Confirmed','Shipped','Delivered','Cancelled'))
);
GO

-- 7a. SALES ORDER ITEMS (products inside each sales order) ------------
CREATE TABLE dbo.SalesOrderItems
(
    SalesOrderItemID  INT IDENTITY(1,1) NOT NULL,
    SalesOrderID      INT               NOT NULL,
    ProductID         INT               NOT NULL,
    Quantity          INT               NOT NULL,
    UnitPrice         DECIMAL(12,2)     NOT NULL,   -- price on the day of the order
    DiscountAmount    DECIMAL(12,2)     NOT NULL CONSTRAINT DF_SOItems_Discount DEFAULT (0),
    GSTPercent        DECIMAL(5,2)      NOT NULL,
    TaxableAmount     AS CONVERT(DECIMAL(12,2), Quantity * UnitPrice - DiscountAmount) PERSISTED,
    TaxAmount         AS CONVERT(DECIMAL(12,2), ROUND((Quantity * UnitPrice - DiscountAmount) * GSTPercent / 100, 2)) PERSISTED,
    CONSTRAINT PK_SalesOrderItems PRIMARY KEY (SalesOrderItemID),
    CONSTRAINT UQ_SOItems_Order_Product UNIQUE (SalesOrderID, ProductID),
    CONSTRAINT FK_SOItems_SO FOREIGN KEY (SalesOrderID) REFERENCES dbo.SalesOrders (SalesOrderID),
    CONSTRAINT FK_SOItems_Products FOREIGN KEY (ProductID) REFERENCES dbo.Products (ProductID),
    CONSTRAINT CK_SOItems_Qty CHECK (Quantity > 0),
    CONSTRAINT CK_SOItems_Price CHECK (UnitPrice >= 0 AND GSTPercent BETWEEN 0 AND 100),
    CONSTRAINT CK_SOItems_Discount CHECK (DiscountAmount >= 0 AND DiscountAmount <= Quantity * UnitPrice)
);
GO

-- 8. INVOICES (one tax invoice per sales order) -----------------------
CREATE TABLE dbo.Invoices
(
    InvoiceID      INT IDENTITY(1,1) NOT NULL,
    InvoiceNumber  VARCHAR(16)       NOT NULL,   -- GST allows up to 16 characters
    SalesOrderID   INT               NOT NULL,
    InvoiceDate    DATETIME2(0)      NOT NULL CONSTRAINT DF_Invoices_Date DEFAULT (SYSDATETIME()),
    DueDate        DATE              NULL,
    PlaceOfSupply  NVARCHAR(80)      NOT NULL,
    TaxableAmount  DECIMAL(12,2)     NOT NULL,
    CGSTAmount     DECIMAL(12,2)     NOT NULL CONSTRAINT DF_Invoices_CGST DEFAULT (0),
    SGSTAmount     DECIMAL(12,2)     NOT NULL CONSTRAINT DF_Invoices_SGST DEFAULT (0),
    IGSTAmount     DECIMAL(12,2)     NOT NULL CONSTRAINT DF_Invoices_IGST DEFAULT (0),
    TotalAmount    AS CONVERT(DECIMAL(14,2), TaxableAmount + CGSTAmount + SGSTAmount + IGSTAmount) PERSISTED,
    Status         VARCHAR(20)       NOT NULL CONSTRAINT DF_Invoices_Status DEFAULT ('Unpaid'),
    CONSTRAINT PK_Invoices PRIMARY KEY (InvoiceID),
    CONSTRAINT UQ_Invoices_Number UNIQUE (InvoiceNumber),
    CONSTRAINT UQ_Invoices_SalesOrder UNIQUE (SalesOrderID),
    CONSTRAINT FK_Invoices_SO FOREIGN KEY (SalesOrderID) REFERENCES dbo.SalesOrders (SalesOrderID),
    CONSTRAINT CK_Invoices_Amounts CHECK (TaxableAmount >= 0 AND CGSTAmount >= 0 AND SGSTAmount >= 0 AND IGSTAmount >= 0),
    CONSTRAINT CK_Invoices_GSTType CHECK (IGSTAmount = 0 OR (CGSTAmount = 0 AND SGSTAmount = 0)),
    CONSTRAINT CK_Invoices_Status CHECK (Status IN ('Unpaid','PartPaid','Paid','Cancelled'))
);
GO

-- 9. PAYMENTS (money a customer pays; part payments are allowed) ------
CREATE TABLE dbo.Payments
(
    PaymentID      INT IDENTITY(1,1) NOT NULL,
    PaymentNumber  VARCHAR(20)       NOT NULL,
    InvoiceID      INT               NOT NULL,
    PaymentDate    DATETIME2(0)      NOT NULL CONSTRAINT DF_Payments_Date DEFAULT (SYSDATETIME()),
    PaymentMethod  VARCHAR(20)       NOT NULL,
    Amount         DECIMAL(12,2)     NOT NULL,
    GatewayRef     VARCHAR(60)       NULL,       -- number given by the bank or gateway
    Status         VARCHAR(20)       NOT NULL CONSTRAINT DF_Payments_Status DEFAULT ('Pending'),
    CONSTRAINT PK_Payments PRIMARY KEY (PaymentID),
    CONSTRAINT UQ_Payments_Number UNIQUE (PaymentNumber),
    CONSTRAINT UQ_Payments_ID_Invoice UNIQUE (PaymentID, InvoiceID),   -- used by BillCumReceipts
    CONSTRAINT FK_Payments_Invoices FOREIGN KEY (InvoiceID) REFERENCES dbo.Invoices (InvoiceID),
    CONSTRAINT CK_Payments_Amount CHECK (Amount > 0),
    CONSTRAINT CK_Payments_Method CHECK (PaymentMethod IN ('UPI','Card','NetBanking','Wallet','COD')),
    CONSTRAINT CK_Payments_Status CHECK (Status IN ('Pending','Success','Failed'))
);
GO

-- 10. BILL CUM RECEIPTS (bill + proof of payment, one per payment) ----
CREATE TABLE dbo.BillCumReceipts
(
    ReceiptID       INT IDENTITY(1,1) NOT NULL,
    ReceiptNumber   VARCHAR(20)       NOT NULL,
    InvoiceID       INT               NOT NULL,
    PaymentID       INT               NOT NULL,
    IssuedByUserID  INT               NULL,      -- empty when the system issues it
    ReceiptDate     DATETIME2(0)      NOT NULL CONSTRAINT DF_Receipts_Date DEFAULT (SYSDATETIME()),
    ReceivedFrom    NVARCHAR(150)     NOT NULL,
    BillAmount      DECIMAL(12,2)     NOT NULL,
    AmountReceived  DECIMAL(12,2)     NOT NULL,
    BalanceDue      DECIMAL(12,2)     NOT NULL CONSTRAINT DF_Receipts_Balance DEFAULT (0),
    Remarks         NVARCHAR(250)     NULL,
    CONSTRAINT PK_BillCumReceipts PRIMARY KEY (ReceiptID),
    CONSTRAINT UQ_Receipts_Number UNIQUE (ReceiptNumber),
    CONSTRAINT UQ_Receipts_Payment UNIQUE (PaymentID),
    -- makes sure the payment really belongs to this invoice
    CONSTRAINT FK_Receipts_Payments FOREIGN KEY (PaymentID, InvoiceID) REFERENCES dbo.Payments (PaymentID, InvoiceID),
    CONSTRAINT FK_Receipts_Users FOREIGN KEY (IssuedByUserID) REFERENCES dbo.Users (UserID),
    CONSTRAINT CK_Receipts_Amounts CHECK (AmountReceived > 0 AND BalanceDue >= 0 AND AmountReceived + BalanceDue <= BillAmount)
);
GO

-- 11. DELIVERIES ------------------------------------------------------
CREATE TABLE dbo.Deliveries
(
    DeliveryID       INT IDENTITY(1,1) NOT NULL,
    SalesOrderID     INT               NOT NULL,
    AgentUserID      INT               NULL,     -- our own delivery person, if any
    CourierName      NVARCHAR(100)     NULL,     -- outside courier, if any
    TrackingNumber   VARCHAR(50)       NULL,
    ShipToName       NVARCHAR(150)     NOT NULL,
    ShipToPhone      VARCHAR(15)       NOT NULL,
    ShipToAddress    NVARCHAR(250)     NOT NULL,
    ShipToCity       NVARCHAR(80)      NOT NULL,
    ShipToState      NVARCHAR(80)      NOT NULL,
    ShipToPinCode    VARCHAR(10)       NOT NULL,
    ShippedDate      DATETIME2(0)      NULL,
    ExpectedDate     DATE              NULL,
    DeliveredDate    DATETIME2(0)      NULL,
    Status           VARCHAR(20)       NOT NULL CONSTRAINT DF_Deliveries_Status DEFAULT ('Pending'),
    CONSTRAINT PK_Deliveries PRIMARY KEY (DeliveryID),
    CONSTRAINT FK_Deliveries_SO FOREIGN KEY (SalesOrderID) REFERENCES dbo.SalesOrders (SalesOrderID),
    CONSTRAINT FK_Deliveries_Users FOREIGN KEY (AgentUserID) REFERENCES dbo.Users (UserID),
    CONSTRAINT CK_Deliveries_Dates CHECK (DeliveredDate >= ShippedDate),
    CONSTRAINT CK_Deliveries_Status CHECK (Status IN ('Pending','Shipped','OutForDelivery','Delivered','Failed'))
);
GO

-- 12. RETURNS (one row per product line being returned) ---------------
CREATE TABLE dbo.Returns
(
    ReturnID          INT IDENTITY(1,1) NOT NULL,
    ReturnNumber      VARCHAR(20)       NOT NULL,
    SalesOrderItemID  INT               NOT NULL,
    Quantity          INT               NOT NULL,
    Reason            NVARCHAR(250)     NOT NULL,
    RequestedDate     DATETIME2(0)      NOT NULL CONSTRAINT DF_Returns_Date DEFAULT (SYSDATETIME()),
    RefundAmount      DECIMAL(12,2)     NOT NULL CONSTRAINT DF_Returns_Refund DEFAULT (0),  -- includes GST
    Status            VARCHAR(20)       NOT NULL CONSTRAINT DF_Returns_Status DEFAULT ('Requested'),
    ClosedDate        DATETIME2(0)      NULL,    -- date rejected or refunded
    CONSTRAINT PK_Returns PRIMARY KEY (ReturnID),
    CONSTRAINT UQ_Returns_Number UNIQUE (ReturnNumber),
    CONSTRAINT FK_Returns_SOItems FOREIGN KEY (SalesOrderItemID) REFERENCES dbo.SalesOrderItems (SalesOrderItemID),
    CONSTRAINT CK_Returns_Qty CHECK (Quantity > 0 AND RefundAmount >= 0),
    CONSTRAINT CK_Returns_Status CHECK (Status IN ('Requested','Approved','PickedUp','Received','Refunded','Rejected'))
);
GO

-- 13. TRANSACTIONS (money book: every amount in or out) ---------------
--     CustomerPayment = money IN   (fill PaymentID)
--     Refund          = money OUT  (fill ReturnID)
--     SupplierPayment = money OUT  (fill PurchaseOrderID)
CREATE TABLE dbo.Transactions
(
    TransactionID      INT IDENTITY(1,1) NOT NULL,
    TransactionNumber  VARCHAR(20)       NOT NULL,
    TransactionDate    DATETIME2(0)      NOT NULL CONSTRAINT DF_Transactions_Date DEFAULT (SYSDATETIME()),
    TransactionType    VARCHAR(20)       NOT NULL,
    Direction          AS CASE WHEN TransactionType = 'CustomerPayment' THEN 'IN' ELSE 'OUT' END,
    PaymentID          INT               NULL,
    ReturnID           INT               NULL,
    PurchaseOrderID    INT               NULL,
    Amount             DECIMAL(12,2)     NOT NULL,
    ReferenceNumber    VARCHAR(60)       NULL,
    Remarks            NVARCHAR(250)     NULL,
    CONSTRAINT PK_Transactions PRIMARY KEY (TransactionID),
    CONSTRAINT UQ_Transactions_Number UNIQUE (TransactionNumber),
    CONSTRAINT FK_Transactions_Payments FOREIGN KEY (PaymentID) REFERENCES dbo.Payments (PaymentID),
    CONSTRAINT FK_Transactions_Returns FOREIGN KEY (ReturnID) REFERENCES dbo.Returns (ReturnID),
    CONSTRAINT FK_Transactions_PO FOREIGN KEY (PurchaseOrderID) REFERENCES dbo.PurchaseOrders (PurchaseOrderID),
    CONSTRAINT CK_Transactions_Amount CHECK (Amount > 0),
    CONSTRAINT CK_Transactions_Source CHECK
    (
        (TransactionType = 'CustomerPayment' AND PaymentID IS NOT NULL AND ReturnID IS NULL AND PurchaseOrderID IS NULL)
     OR (TransactionType = 'Refund'          AND ReturnID IS NOT NULL AND PaymentID IS NULL AND PurchaseOrderID IS NULL)
     OR (TransactionType = 'SupplierPayment' AND PurchaseOrderID IS NOT NULL AND PaymentID IS NULL AND ReturnID IS NULL)
    )
);
GO

/* =====================================================================
   PART 2 - INDEXES (faster joins on the linking columns)
   ===================================================================== */
CREATE INDEX IX_Users_RoleID              ON dbo.Users (RoleID);
CREATE INDEX IX_Products_SupplierID       ON dbo.Products (SupplierID);
CREATE INDEX IX_PO_SupplierID             ON dbo.PurchaseOrders (SupplierID);
CREATE INDEX IX_POItems_ProductID         ON dbo.PurchaseOrderItems (ProductID);
CREATE INDEX IX_SO_CustomerID_OrderDate   ON dbo.SalesOrders (CustomerID, OrderDate);
CREATE INDEX IX_SOItems_ProductID         ON dbo.SalesOrderItems (ProductID);
CREATE INDEX IX_Payments_InvoiceID        ON dbo.Payments (InvoiceID);
CREATE INDEX IX_Receipts_InvoiceID        ON dbo.BillCumReceipts (InvoiceID);
CREATE INDEX IX_Deliveries_SalesOrderID   ON dbo.Deliveries (SalesOrderID);
CREATE INDEX IX_Returns_SalesOrderItemID  ON dbo.Returns (SalesOrderItemID);
CREATE INDEX IX_Transactions_PaymentID    ON dbo.Transactions (PaymentID);
CREATE INDEX IX_Transactions_ReturnID     ON dbo.Transactions (ReturnID);
CREATE INDEX IX_Transactions_POID         ON dbo.Transactions (PurchaseOrderID);

-- One login can belong to only one customer or one supplier
CREATE UNIQUE INDEX UX_Customers_UserID ON dbo.Customers (UserID) WHERE UserID IS NOT NULL;
CREATE UNIQUE INDEX UX_Suppliers_UserID ON dbo.Suppliers (UserID) WHERE UserID IS NOT NULL;
GO

/* =====================================================================
   PART 3 - SAMPLE DATA (5 rows per table; all saved together or not at all)
   ===================================================================== */
SET XACT_ABORT ON;
BEGIN TRANSACTION;

INSERT INTO dbo.Roles (RoleName, Description) VALUES
(N'Admin',         N'Full access'),
(N'Staff',         N'Handles orders, stock and receipts'),
(N'Supplier',      N'Sees own purchase orders'),
(N'Customer',      N'Shops on the site'),
(N'DeliveryAgent', N'Delivers orders');

-- Replace the sample hashes with real ones from your application
INSERT INTO dbo.Users (RoleID, UserName, Email, PasswordHash, FullName, Phone) VALUES
(1, N'admin',   N'admin@example.com',   'SAMPLE_HASH_1', N'Arun Kumar',   '9000000001'),
(2, N'meena',   N'meena@example.com',   'SAMPLE_HASH_2', N'Meena Rao',    '9000000002'),
(3, N'techhub', N'sales@techhub.example.com', 'SAMPLE_HASH_3', N'Vikram Shetty', '9000000003'),
(4, N'priya',   N'priya@example.com',   'SAMPLE_HASH_4', N'Priya Nair',   '9000000004'),
(5, N'ravi',    N'ravi@example.com',    'SAMPLE_HASH_5', N'Ravi Gowda',   '9000000005');

INSERT INTO dbo.Suppliers (UserID, SupplierName, ContactPerson, Email, Phone, GSTIN, AddressLine, City, StateName, PinCode) VALUES
(3,    N'TechHub Traders',     N'Vikram Shetty', N'sales@techhub.example.com',   '9000000003', '29AAAAA0000A1Z1', N'12 SP Road',         N'Bengaluru',  N'Karnataka',   '560002'),
(NULL, N'Kongu Textiles',      N'Selvam P',      N'orders@kongu.example.com',    '9000000012', '33BBBBB0000B1Z2', N'45 Kumaran Road',    N'Tiruppur',   N'Tamil Nadu',  '641601'),
(NULL, N'SteelCraft Home',     N'Anita Shah',    N'info@steelcraft.example.com', '9000000013', '27CCCCC0000C1Z3', N'8 Market Yard',      N'Pune',       N'Maharashtra', '411037'),
(NULL, N'BrightLite Lamps',    N'Suresh Reddy',  N'hello@bright.example.com',    '9000000014', '36DDDDD0000D1Z4', N'22 Industrial Area', N'Hyderabad',  N'Telangana',   '500037'),
(NULL, N'Pollachi Oil Mill',   N'Kavitha M',     N'mill@pollachi.example.com',   '9000000015', '33EEEEE0000E1Z5', N'3 Palakkad Road',    N'Pollachi',   N'Tamil Nadu',  '642001');

INSERT INTO dbo.Customers (UserID, CustomerName, Email, Phone, AddressLine, City, StateName, PinCode) VALUES
(4,    N'Priya Nair',    N'priya@example.com',   '9000000004', N'14 ITPL Main Road',  N'Bengaluru',  N'Karnataka',  '560066'),
(NULL, N'Karthik S',     N'karthik@example.com', '9000000022', N'27 Avinashi Road',   N'Coimbatore', N'Tamil Nadu', '641018'),
(NULL, N'Deepa Hegde',   N'deepa@example.com',   '9000000023', N'5 Sayyaji Rao Road', N'Mysuru',     N'Karnataka',  '570001'),
(NULL, N'Imran Khan',    N'imran@example.com',   '9000000024', N'81 Banjara Hills',   N'Hyderabad',  N'Telangana',  '500034'),
(NULL, N'Lakshmi Iyer',  N'lakshmi@example.com', '9000000025', N'19 Anna Nagar',      N'Chennai',    N'Tamil Nadu', '600040');

-- StockQuantity = quantity received from suppliers minus quantity sold
INSERT INTO dbo.Products (SupplierID, SKU, ProductName, Category, HSNCode, CostPrice, SellingPrice, GSTPercent, StockQuantity) VALUES
(1, 'ELE-001', N'Wireless Mouse',             N'Electronics', '8471', 350.00,  500.00, 18.00, 98),
(2, 'CLO-001', N'Cotton Shirt',               N'Clothing',    '6205', 500.00,  800.00,  5.00, 48),
(3, 'HOM-001', N'Steel Water Bottle 1L',      N'Home',        '7323', 240.00,  400.00,  5.00, 77),
(4, 'HOM-002', N'LED Desk Lamp',              N'Home',        '9405', 600.00, 1000.00, 18.00, 29),
(5, 'GRO-001', N'Cold Pressed Coconut Oil 1L', N'Grocery',    '1513', 280.00,  400.00,  5.00, 16);

INSERT INTO dbo.PurchaseOrders (PONumber, SupplierID, CreatedByUserID, OrderDate, ExpectedDate, SubTotal, TaxAmount, Status) VALUES
('PO-2026-0001', 1, 1, '2026-11-02T10:00:00', '2026-11-07', 35000.00, 6300.00, 'Received'),
('PO-2026-0002', 2, 2, '2026-11-02T11:30:00', '2026-11-09', 25000.00, 1250.00, 'Received'),
('PO-2026-0003', 3, 2, '2026-11-03T09:45:00', '2026-11-10', 19200.00,  960.00, 'Received'),
('PO-2026-0004', 4, 1, '2026-11-04T15:20:00', '2026-11-11', 18000.00, 3240.00, 'Received'),
('PO-2026-0005', 5, 2, '2026-11-25T12:10:00', '2026-12-10', 11200.00,  560.00, 'PartReceived');

INSERT INTO dbo.PurchaseOrderItems (PurchaseOrderID, ProductID, Quantity, ReceivedQuantity, UnitCost, GSTPercent) VALUES
(1, 1, 100, 100, 350.00, 18.00),
(2, 2,  50,  50, 500.00,  5.00),
(3, 3,  80,  80, 240.00,  5.00),
(4, 4,  30,  30, 600.00, 18.00),
(5, 5,  40,  20, 280.00,  5.00);

INSERT INTO dbo.SalesOrders (OrderNumber, CustomerID, OrderDate, SubTotal, TaxAmount, Status) VALUES
('SO-2026-0001', 1, '2026-11-16T10:15:00', 1000.00, 180.00, 'Delivered'),
('SO-2026-0002', 2, '2026-11-17T18:40:00', 1600.00,  80.00, 'Delivered'),
('SO-2026-0003', 3, '2026-11-18T09:05:00', 1200.00,  60.00, 'Delivered'),
('SO-2026-0004', 4, '2026-11-20T21:30:00', 1000.00, 180.00, 'Delivered'),
('SO-2026-0005', 5, '2026-12-05T13:00:00', 1600.00,  80.00, 'Shipped');

INSERT INTO dbo.SalesOrderItems (SalesOrderID, ProductID, Quantity, UnitPrice, DiscountAmount, GSTPercent) VALUES
(1, 1, 2,  500.00, 0, 18.00),
(2, 2, 2,  800.00, 0,  5.00),
(3, 3, 3,  400.00, 0,  5.00),
(4, 4, 1, 1000.00, 0, 18.00),
(5, 5, 4,  400.00, 0,  5.00);

INSERT INTO dbo.Invoices (InvoiceNumber, SalesOrderID, InvoiceDate, DueDate, PlaceOfSupply, TaxableAmount, CGSTAmount, SGSTAmount, IGSTAmount, Status) VALUES
('INV-2026-0001', 1, '2026-11-16T10:16:00', '2026-11-16', N'Karnataka',  1000.00, 90.00, 90.00,   0.00, 'Paid'),
('INV-2026-0002', 2, '2026-11-17T18:41:00', '2026-11-17', N'Tamil Nadu', 1600.00,  0.00,  0.00,  80.00, 'Paid'),
('INV-2026-0003', 3, '2026-11-18T09:06:00', '2026-11-21', N'Karnataka',  1200.00, 30.00, 30.00,   0.00, 'Paid'),
('INV-2026-0004', 4, '2026-11-20T21:31:00', '2026-11-20', N'Telangana',  1000.00,  0.00,  0.00, 180.00, 'Paid'),
('INV-2026-0005', 5, '2026-12-05T13:01:00', '2026-12-05', N'Tamil Nadu', 1600.00,  0.00,  0.00,  80.00, 'Paid');

-- Payment 3 is Cash on Delivery, so it is paid on the delivery date
INSERT INTO dbo.Payments (PaymentNumber, InvoiceID, PaymentDate, PaymentMethod, Amount, GatewayRef, Status) VALUES
('PAY-2026-0001', 1, '2026-11-16T10:18:00', 'UPI',        1180.00, 'UPI-SAMPLE-1001',  'Success'),
('PAY-2026-0002', 2, '2026-11-17T18:43:00', 'Card',       1680.00, 'CARD-SAMPLE-1002', 'Success'),
('PAY-2026-0003', 3, '2026-11-21T16:30:00', 'COD',        1260.00, NULL,               'Success'),
('PAY-2026-0004', 4, '2026-11-20T21:34:00', 'NetBanking', 1180.00, 'NB-SAMPLE-1004',   'Success'),
('PAY-2026-0005', 5, '2026-12-05T13:03:00', 'UPI',        1680.00, 'UPI-SAMPLE-1005',  'Success');

INSERT INTO dbo.BillCumReceipts (ReceiptNumber, InvoiceID, PaymentID, IssuedByUserID, ReceiptDate, ReceivedFrom, BillAmount, AmountReceived, BalanceDue, Remarks) VALUES
('BCR-2026-0001', 1, 1, NULL, '2026-11-16T10:19:00', N'Priya Nair',   1180.00, 1180.00, 0, N'Paid by UPI'),
('BCR-2026-0002', 2, 2, NULL, '2026-11-17T18:44:00', N'Karthik S',    1680.00, 1680.00, 0, N'Paid by card'),
('BCR-2026-0003', 3, 3, 5,    '2026-11-21T16:31:00', N'Deepa Hegde',  1260.00, 1260.00, 0, N'Cash collected at delivery'),
('BCR-2026-0004', 4, 4, NULL, '2026-11-20T21:35:00', N'Imran Khan',   1180.00, 1180.00, 0, N'Paid by net banking'),
('BCR-2026-0005', 5, 5, NULL, '2026-12-05T13:04:00', N'Lakshmi Iyer', 1680.00, 1680.00, 0, N'Paid by UPI');

INSERT INTO dbo.Deliveries (SalesOrderID, AgentUserID, CourierName, TrackingNumber, ShipToName, ShipToPhone, ShipToAddress, ShipToCity, ShipToState, ShipToPinCode, ShippedDate, ExpectedDate, DeliveredDate, Status) VALUES
(1, 5,    NULL,              'TRK-1001', N'Priya Nair',   '9000000004', N'14 ITPL Main Road',  N'Bengaluru',  N'Karnataka',  '560066', '2026-11-17T09:00:00', '2026-11-18', '2026-11-17T17:20:00', 'Delivered'),
(2, NULL, N'Sample Courier', 'TRK-1002', N'Karthik S',    '9000000022', N'27 Avinashi Road',   N'Coimbatore', N'Tamil Nadu', '641018', '2026-11-18T09:00:00', '2026-11-21', '2026-11-20T14:10:00', 'Delivered'),
(3, 5,    NULL,              'TRK-1003', N'Deepa Hegde',  '9000000023', N'5 Sayyaji Rao Road', N'Mysuru',     N'Karnataka',  '570001', '2026-11-20T09:00:00', '2026-11-21', '2026-11-21T16:30:00', 'Delivered'),
(4, NULL, N'Sample Courier', 'TRK-1004', N'Imran Khan',   '9000000024', N'81 Banjara Hills',   N'Hyderabad',  N'Telangana',  '500034', '2026-11-21T09:00:00', '2026-11-25', '2026-11-24T12:45:00', 'Delivered'),
(5, NULL, N'Sample Courier', 'TRK-1005', N'Lakshmi Iyer', '9000000025', N'19 Anna Nagar',      N'Chennai',    N'Tamil Nadu', '600040', '2026-12-06T09:00:00', '2026-12-09', NULL,                  'Shipped');

-- Order 5 is not delivered yet, so order 3 has two return requests instead
INSERT INTO dbo.Returns (ReturnNumber, SalesOrderItemID, Quantity, Reason, RequestedDate, RefundAmount, Status, ClosedDate) VALUES
('RET-2026-0001', 1, 1, N'One mouse not working',          '2026-11-19T11:00:00',  590.00, 'Approved',  NULL),
('RET-2026-0002', 2, 1, N'Wrong size',                     '2026-11-22T10:30:00',  840.00, 'Requested', NULL),
('RET-2026-0003', 3, 1, N'Changed mind, bottle was used',  '2026-11-23T15:00:00',    0.00, 'Rejected',  '2026-11-24T10:00:00'),
('RET-2026-0004', 4, 1, N'Lamp arrived broken',            '2026-11-25T09:15:00', 1180.00, 'PickedUp',  NULL),
('RET-2026-0005', 3, 1, N'Second bottle is leaking',       '2026-11-26T18:20:00',  420.00, 'Requested', NULL);

-- No refund or supplier payment has been made yet, so all 5 rows are money IN
INSERT INTO dbo.Transactions (TransactionNumber, TransactionDate, TransactionType, PaymentID, ReturnID, PurchaseOrderID, Amount, ReferenceNumber, Remarks) VALUES
('TXN-2026-0001', '2026-11-16T10:18:00', 'CustomerPayment', 1, NULL, NULL, 1180.00, 'UPI-SAMPLE-1001',  N'Payment for INV-2026-0001'),
('TXN-2026-0002', '2026-11-17T18:43:00', 'CustomerPayment', 2, NULL, NULL, 1680.00, 'CARD-SAMPLE-1002', N'Payment for INV-2026-0002'),
('TXN-2026-0003', '2026-11-21T16:30:00', 'CustomerPayment', 3, NULL, NULL, 1260.00, NULL,               N'Cash for INV-2026-0003'),
('TXN-2026-0004', '2026-11-20T21:34:00', 'CustomerPayment', 4, NULL, NULL, 1180.00, 'NB-SAMPLE-1004',   N'Payment for INV-2026-0004'),
('TXN-2026-0005', '2026-12-05T13:03:00', 'CustomerPayment', 5, NULL, NULL, 1680.00, 'UPI-SAMPLE-1005',  N'Payment for INV-2026-0005');

COMMIT TRANSACTION;
GO

/* =====================================================================
   PART 4 - CHECK THE RESULT
   ===================================================================== */

-- Every table should show 5 rows (15 tables)
SELECT t.name AS TableName, SUM(p.rows) AS TotalRows
FROM sys.tables AS t
JOIN sys.partitions AS p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
WHERE t.is_ms_shipped = 0
GROUP BY t.name
ORDER BY t.name;

-- Each order from customer to delivery
SELECT so.OrderNumber, c.CustomerName, pr.ProductName, si.Quantity,
       so.TotalAmount, i.InvoiceNumber, p.PaymentMethod, p.Status AS PaymentStatus,
       r.ReceiptNumber, d.Status AS DeliveryStatus
FROM dbo.SalesOrders AS so
JOIN dbo.Customers AS c        ON c.CustomerID = so.CustomerID
JOIN dbo.SalesOrderItems AS si ON si.SalesOrderID = so.SalesOrderID
JOIN dbo.Products AS pr        ON pr.ProductID = si.ProductID
LEFT JOIN dbo.Invoices AS i        ON i.SalesOrderID = so.SalesOrderID
LEFT JOIN dbo.Payments AS p        ON p.InvoiceID = i.InvoiceID
LEFT JOIN dbo.BillCumReceipts AS r ON r.PaymentID = p.PaymentID
LEFT JOIN dbo.Deliveries AS d      ON d.SalesOrderID = so.SalesOrderID
ORDER BY so.SalesOrderID;
GO

SET NOEXEC OFF;
GO
