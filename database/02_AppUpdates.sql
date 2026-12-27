/* =====================================================================
   CHANGES THE WEB APPLICATION NEEDS
   Run this AFTER 01_ECommerceDB.sql. It is safe to run more than once.

   1. Payment methods become: Cash, CreditCard, DebitCard, NetBanking, UPI
      Old rows are converted: COD -> Cash, Card -> DebitCard
   2. Payments gets 2 new columns to remember the payment company's numbers
   3. New table DocumentNumbers gives the next order / invoice number
   ===================================================================== */
USE ECommerceDB;
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.Payments', N'U') IS NULL
BEGIN
    RAISERROR(N'Run 01_ECommerceDB.sql first. Script stopped.', 16, 1);
    SET NOEXEC ON;
END
GO

IF COL_LENGTH(N'dbo.Payments', N'Provider') IS NULL
    ALTER TABLE dbo.Payments ADD Provider VARCHAR(20) NULL;          -- Cash, Simulator or Razorpay
IF COL_LENGTH(N'dbo.Payments', N'GatewayOrderRef') IS NULL
    ALTER TABLE dbo.Payments ADD GatewayOrderRef VARCHAR(60) NULL;   -- order number at the payment company
GO

BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.CK_Payments_Method', N'C') IS NOT NULL
    ALTER TABLE dbo.Payments DROP CONSTRAINT CK_Payments_Method;

UPDATE dbo.Payments SET PaymentMethod = 'Cash'      WHERE PaymentMethod = 'COD';
UPDATE dbo.Payments SET PaymentMethod = 'DebitCard' WHERE PaymentMethod = 'Card';

ALTER TABLE dbo.Payments WITH CHECK ADD CONSTRAINT CK_Payments_Method
    CHECK (PaymentMethod IN ('Cash','CreditCard','DebitCard','NetBanking','UPI','Wallet'));
COMMIT TRANSACTION;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Payments_GatewayOrderRef' AND object_id = OBJECT_ID(N'dbo.Payments'))
    CREATE UNIQUE INDEX UX_Payments_GatewayOrderRef ON dbo.Payments (GatewayOrderRef) WHERE GatewayOrderRef IS NOT NULL;
GO

IF OBJECT_ID(N'dbo.DocumentNumbers', N'U') IS NULL
    CREATE TABLE dbo.DocumentNumbers
    (
        DocType     VARCHAR(5) NOT NULL CONSTRAINT PK_DocumentNumbers PRIMARY KEY,
        LastNumber  INT        NOT NULL
    );
GO

-- Start each number after the rows that already exist
INSERT INTO dbo.DocumentNumbers (DocType, LastNumber)
SELECT s.DocType, s.LastNumber
FROM
(
    SELECT 'SO'  AS DocType, ISNULL(MAX(SalesOrderID), 0) AS LastNumber FROM dbo.SalesOrders
    UNION ALL SELECT 'PO',  ISNULL(MAX(PurchaseOrderID), 0) FROM dbo.PurchaseOrders
    UNION ALL SELECT 'INV', ISNULL(MAX(InvoiceID), 0)       FROM dbo.Invoices
    UNION ALL SELECT 'PAY', ISNULL(MAX(PaymentID), 0)       FROM dbo.Payments
    UNION ALL SELECT 'BCR', ISNULL(MAX(ReceiptID), 0)       FROM dbo.BillCumReceipts
    UNION ALL SELECT 'RET', ISNULL(MAX(ReturnID), 0)        FROM dbo.Returns
    UNION ALL SELECT 'TXN', ISNULL(MAX(TransactionID), 0)   FROM dbo.Transactions
) AS s
WHERE NOT EXISTS (SELECT 1 FROM dbo.DocumentNumbers AS d WHERE d.DocType = s.DocType);
GO

SELECT DocType, LastNumber FROM dbo.DocumentNumbers ORDER BY DocType;
GO
SET NOEXEC OFF;
GO
