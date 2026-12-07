-- CSEN 503 chat database (SQL Server, T-SQL).
-- The server runs this on every start. Each part only runs if it's missing,
-- so it's safe to run again and never touches existing data.
-- GO separates the batches (the server runs them one by one).
GO

IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
CREATE TABLE dbo.Users
(
    Username     NVARCHAR(32)  NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
    PasswordHash VARCHAR(100)  NOT NULL,   -- PBKDF2-SHA256, base64
    Salt         VARCHAR(100)  NOT NULL,   -- random per user, base64
    CreatedAtMs  BIGINT        NOT NULL
);
GO

IF OBJECT_ID(N'dbo.Messages', N'U') IS NULL
CREATE TABLE dbo.Messages
(
    Id                 BIGINT           NOT NULL CONSTRAINT PK_Messages PRIMARY KEY,  -- 1, 2, 3 ... in arrival order
    ClientMessageId    UNIQUEIDENTIFIER NOT NULL CONSTRAINT UQ_Messages_ClientMessageId UNIQUE,  -- stops duplicates
    Sender             NVARCHAR(32)     NOT NULL CONSTRAINT FK_Messages_Sender REFERENCES dbo.Users (Username),
    Recipient          NVARCHAR(40)     NOT NULL,   -- a username, or 'group:<name>'
    Body               NVARCHAR(4000)   NOT NULL,
    ClientSentAtMs     BIGINT           NOT NULL,
    ServerReceivedAtMs BIGINT           NOT NULL
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Messages_Recipient')
CREATE INDEX IX_Messages_Recipient ON dbo.Messages (Recipient, Id);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Messages_Sender')
CREATE INDEX IX_Messages_Sender ON dbo.Messages (Sender, Id);
GO

IF OBJECT_ID(N'dbo.ChatGroups', N'U') IS NULL
CREATE TABLE dbo.ChatGroups
(
    Name        NVARCHAR(32) NOT NULL CONSTRAINT PK_ChatGroups PRIMARY KEY,
    CreatedBy   NVARCHAR(32) NOT NULL CONSTRAINT FK_ChatGroups_CreatedBy REFERENCES dbo.Users (Username),
    CreatedAtMs BIGINT       NOT NULL
);
GO

IF OBJECT_ID(N'dbo.GroupMembers', N'U') IS NULL
CREATE TABLE dbo.GroupMembers
(
    GroupName NVARCHAR(32) NOT NULL CONSTRAINT FK_GroupMembers_Group REFERENCES dbo.ChatGroups (Name),
    Username  NVARCHAR(32) NOT NULL CONSTRAINT FK_GroupMembers_User REFERENCES dbo.Users (Username),
    Position  INT          NOT NULL,   -- keeps the members in the order they were added
    CONSTRAINT PK_GroupMembers PRIMARY KEY (GroupName, Username)
);
GO

IF OBJECT_ID(N'dbo.Measurements', N'U') IS NULL
CREATE TABLE dbo.Measurements
(
    Id               INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Measurements PRIMARY KEY,
    AtMs             BIGINT        NOT NULL,
    Username         NVARCHAR(32)  NOT NULL,
    Label            NVARCHAR(100) NOT NULL CONSTRAINT DF_Measurements_Label DEFAULT (N''),
    Transport        VARCHAR(5)    NOT NULL,   -- HTTP or HTTPS
    MessageBytes     INT           NOT NULL,
    ConnectedClients INT           NOT NULL
);
GO

IF OBJECT_ID(N'dbo.MeasurementSamples', N'U') IS NULL
CREATE TABLE dbo.MeasurementSamples
(
    MeasurementId INT   NOT NULL CONSTRAINT FK_MeasurementSamples_Measurement REFERENCES dbo.Measurements (Id),
    Seq           INT   NOT NULL,
    Ms            FLOAT NOT NULL,
    CONSTRAINT PK_MeasurementSamples PRIMARY KEY (MeasurementId, Seq)
);
GO
