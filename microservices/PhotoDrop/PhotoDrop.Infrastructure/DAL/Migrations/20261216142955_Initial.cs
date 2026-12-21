using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PhotoDrop.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261216142955_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Events",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                EventDate = table.Column<DateOnly>(type: "date", nullable: true),
                OrganizerLabel = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                Greeting = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CoverFileId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                CodeRotatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ClosesAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                ClosedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                ArchivedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                GuestNameMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                PerDeviceLimit = table.Column<int>(type: "integer", nullable: true),
                AllowVideos = table.Column<bool>(type: "boolean", nullable: false),
                MaxPhotoBytes = table.Column<long>(type: "bigint", nullable: false),
                MaxVideoBytes = table.Column<long>(type: "bigint", nullable: false),
                PinHash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                NotifyOwner = table.Column<bool>(type: "boolean", nullable: false),
                LastNotifiedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                UnnotifiedUploads = table.Column<int>(type: "integer", nullable: false),
                EndReminderEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                EndReminderSentAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                OwnerSuspendedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Events", x => x.Id);
                table.CheckConstraint("CK_Events_ClosedAt", "\"Status\" = 'Active' OR \"ClosedAt\" IS NOT NULL");
                table.CheckConstraint("CK_Events_PerDeviceLimit", "\"PerDeviceLimit\" IS NULL OR \"PerDeviceLimit\" > 0");
            });

        migrationBuilder.CreateTable(
            name: "InboxState",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                ConsumerId = table.Column<Guid>(type: "uuid", nullable: false),
                LockId = table.Column<Guid>(type: "uuid", nullable: false),
                RowVersion = table.Column<byte[]>(type: "bytea", rowVersion: true, nullable: true),
                Received = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ReceiveCount = table.Column<int>(type: "integer", nullable: false),
                ExpirationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                Consumed = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                Delivered = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                LastSequenceNumber = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InboxState", x => x.Id);
                table.UniqueConstraint("AK_InboxState_MessageId_ConsumerId", x => new { x.MessageId, x.ConsumerId });
            });

        migrationBuilder.CreateTable(
            name: "OutboxState",
            columns: table => new
            {
                OutboxId = table.Column<Guid>(type: "uuid", nullable: false),
                LockId = table.Column<Guid>(type: "uuid", nullable: false),
                RowVersion = table.Column<byte[]>(type: "bytea", rowVersion: true, nullable: true),
                Created = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                Delivered = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                LastSequenceNumber = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxState", x => x.OutboxId);
            });

        migrationBuilder.CreateTable(
            name: "PendingConnections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                Provider = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                AccountEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                AccountSubject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                EncryptedRefreshToken = table.Column<byte[]>(type: "bytea", nullable: false),
                KeyId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Scopes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                EventId = table.Column<Guid>(type: "uuid", nullable: true),
                FolderId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                FolderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                FolderWebUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                LastTest = table.Column<string>(type: "jsonb", nullable: true),
                LastTestOk = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PendingConnections", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EventStorages",
            columns: table => new
            {
                EventId = table.Column<Guid>(type: "uuid", nullable: false),
                Provider = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                AccountEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                AccountSubject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                EncryptedRefreshToken = table.Column<byte[]>(type: "bytea", nullable: true),
                KeyId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Scopes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                FolderId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                FolderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                FolderWebUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                PreviousFolderId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                PreviousFolderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PreviousFolderWebUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                PreviousFolderChangedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                LastError = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                LastTestAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                LastTestOk = table.Column<bool>(type: "boolean", nullable: false),
                LowSpace = table.Column<bool>(type: "boolean", nullable: false),
                ConnectedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                EndedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                RevokeAfter = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                ErrorNotifiedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                LowSpaceNotifiedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EventStorages", x => x.EventId);
                table.ForeignKey(
                    name: "FK_EventStorages_Events_EventId",
                    column: x => x.EventId,
                    principalTable: "Events",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Uploads",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EventId = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                GuestName = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                OriginalName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                MimeType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                DeclaredBytes = table.Column<long>(type: "bigint", nullable: false),
                Mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                FolderId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                DriveFileId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                WebViewLink = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RejectReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                CompletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Uploads", x => x.Id);
                table.CheckConstraint("CK_Uploads_DeclaredBytes", "\"DeclaredBytes\" > 0");
                table.ForeignKey(
                    name: "FK_Uploads_Events_EventId",
                    column: x => x.EventId,
                    principalTable: "Events",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "OutboxMessage",
            columns: table => new
            {
                SequenceNumber = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                EnqueueTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                SentTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                Headers = table.Column<string>(type: "text", nullable: true),
                Properties = table.Column<string>(type: "text", nullable: true),
                InboxMessageId = table.Column<Guid>(type: "uuid", nullable: true),
                InboxConsumerId = table.Column<Guid>(type: "uuid", nullable: true),
                OutboxId = table.Column<Guid>(type: "uuid", nullable: true),
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                ContentType = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                MessageType = table.Column<string>(type: "text", nullable: false),
                Body = table.Column<string>(type: "text", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: true),
                CorrelationId = table.Column<Guid>(type: "uuid", nullable: true),
                InitiatorId = table.Column<Guid>(type: "uuid", nullable: true),
                RequestId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceAddress = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                DestinationAddress = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ResponseAddress = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                FaultAddress = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ExpirationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxMessage", x => x.SequenceNumber);
                table.ForeignKey(
                    name: "FK_OutboxMessage_InboxState_InboxMessageId_InboxConsumerId",
                    columns: x => new { x.InboxMessageId, x.InboxConsumerId },
                    principalTable: "InboxState",
                    principalColumns: new[] { "MessageId", "ConsumerId" });
                table.ForeignKey(
                    name: "FK_OutboxMessage_OutboxState_OutboxId",
                    column: x => x.OutboxId,
                    principalTable: "OutboxState",
                    principalColumn: "OutboxId");
            });

        migrationBuilder.CreateIndex(
            name: "IX_Events_ClosesAt_EndReminderDue",
            table: "Events",
            column: "ClosesAt",
            filter: "\"EndReminderEnabled\" AND \"EndReminderSentAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Events_Code",
            table: "Events",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Events_OwnerUserId_Status_CreatedAt",
            table: "Events",
            columns: new[] { "OwnerUserId", "Status", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Events_Status_ClosesAt",
            table: "Events",
            columns: new[] { "Status", "ClosesAt" });

        migrationBuilder.CreateIndex(
            name: "IX_EventStorages_Provider_AccountSubject",
            table: "EventStorages",
            columns: new[] { "Provider", "AccountSubject" });

        migrationBuilder.CreateIndex(
            name: "IX_EventStorages_RevokeAfter",
            table: "EventStorages",
            column: "RevokeAfter",
            filter: "\"EncryptedRefreshToken\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_InboxState_Delivered",
            table: "InboxState",
            column: "Delivered");

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_EnqueueTime",
            table: "OutboxMessage",
            column: "EnqueueTime");

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_ExpirationTime",
            table: "OutboxMessage",
            column: "ExpirationTime");

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_InboxMessageId_InboxConsumerId_SequenceNumber",
            table: "OutboxMessage",
            columns: new[] { "InboxMessageId", "InboxConsumerId", "SequenceNumber" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_OutboxId_SequenceNumber",
            table: "OutboxMessage",
            columns: new[] { "OutboxId", "SequenceNumber" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OutboxState_Created",
            table: "OutboxState",
            column: "Created");

        migrationBuilder.CreateIndex(
            name: "IX_PendingConnections_ExpiresAt",
            table: "PendingConnections",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_PendingConnections_OwnerUserId",
            table: "PendingConnections",
            column: "OwnerUserId");

        migrationBuilder.CreateIndex(
            name: "IX_PendingConnections_Provider_AccountSubject",
            table: "PendingConnections",
            columns: new[] { "Provider", "AccountSubject" });

        migrationBuilder.CreateIndex(
            name: "IX_Uploads_CreatedAt",
            table: "Uploads",
            column: "CreatedAt",
            filter: "\"Status\" = 'Pending'");

        migrationBuilder.CreateIndex(
            name: "IX_Uploads_EventId_DeviceId",
            table: "Uploads",
            columns: new[] { "EventId", "DeviceId" });

        migrationBuilder.CreateIndex(
            name: "IX_Uploads_EventId_FolderId_Status_CreatedAt",
            table: "Uploads",
            columns: new[] { "EventId", "FolderId", "Status", "CreatedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EventStorages");

        migrationBuilder.DropTable(
            name: "OutboxMessage");

        migrationBuilder.DropTable(
            name: "PendingConnections");

        migrationBuilder.DropTable(
            name: "Uploads");

        migrationBuilder.DropTable(
            name: "InboxState");

        migrationBuilder.DropTable(
            name: "OutboxState");

        migrationBuilder.DropTable(
            name: "Events");
    }
}
