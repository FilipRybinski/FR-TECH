using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261220124832_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateSequence(
            name: "SignInReservationNumbers");

        migrationBuilder.CreateTable(
            name: "DataProtectionKeys",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                FriendlyName = table.Column<string>(type: "text", nullable: true),
                Xml = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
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
            name: "Roles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Roles", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SignInAttempts",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                FailedCount = table.Column<int>(type: "integer", nullable: false),
                WindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                LockedUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                Reservations = table.Column<long[]>(type: "bigint[]", nullable: false, defaultValueSql: "ARRAY[]::bigint[]"),
                LockReservation = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInAttempts", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "SignInCodeRequests",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: true),
                AccessStamp = table.Column<Guid>(type: "uuid", nullable: true),
                IssuedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                Admitted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                ForSignUp = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInCodeRequests", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SignUpCounters",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                WindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                Count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignUpCounters", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "SignUpTickets",
            columns: table => new
            {
                Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                Method = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                CodeHash = table.Column<byte[]>(type: "bytea", nullable: true),
                KeyProtected = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                SecretHash = table.Column<byte[]>(type: "bytea", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ConsumedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignUpTickets", x => x.Email);
                table.CheckConstraint("CK_SignUpTickets_Method_Material", "(\"Method\" = 'Code' AND \"SecretHash\" IS NULL AND (\"CodeHash\" IS NULL) = (\"KeyProtected\" IS NULL)) OR (\"Method\" = 'Link' AND \"CodeHash\" IS NULL AND \"KeyProtected\" IS NULL)");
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

        migrationBuilder.CreateTable(
            name: "Identities",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Email = table.Column<string>(type: "text", nullable: false),
                GoogleSubject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                GoogleEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                GoogleLinkedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                HasPassword = table.Column<bool>(type: "boolean", nullable: false),
                PasswordChangedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                PendingEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                PendingEmailRequestedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                TwoFactorSecret = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                TwoFactorEnabledAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                TwoFactorLastStep = table.Column<long>(type: "bigint", nullable: true),
                TwoFactorPendingSecret = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                TwoFactorPendingAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                DeactivatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                Password = table.Column<string>(type: "text", nullable: false),
                RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                TermsAcceptedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                TermsVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                EmailConfirmedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                AccessStamp = table.Column<Guid>(type: "uuid", nullable: false),
                AccessChangedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                BlockedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                BlockedUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                BlockReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ShowBlockReason = table.Column<bool>(type: "boolean", nullable: false),
                BlockedById = table.Column<Guid>(type: "uuid", nullable: true),
                LastSignInAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                DeletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                DeletedById = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Identities", x => x.Id);
                table.ForeignKey(
                    name: "FK_Identities_Roles_RoleId",
                    column: x => x.RoleId,
                    principalTable: "Roles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AdminAuditEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TargetUserId = table.Column<Guid>(type: "uuid", nullable: false),
                ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                ActorEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                Action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                DetailsJson = table.Column<string>(type: "jsonb", nullable: true),
                At = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AdminAuditEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_AdminAuditEntries_Identities_TargetUserId",
                    column: x => x.TargetUserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "DashboardLayouts",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Desktop = table.Column<string>(type: "jsonb", nullable: false),
                Mobile = table.Column<string>(type: "jsonb", nullable: true),
                Version = table.Column<int>(type: "integer", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DashboardLayouts", x => x.UserId);
                table.ForeignKey(
                    name: "FK_DashboardLayouts_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "GoogleLinkRequests",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                SecretHash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                UsedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GoogleLinkRequests", x => x.Id);
                table.ForeignKey(
                    name: "FK_GoogleLinkRequests_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "KnownBrowsers",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                BrowserHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FirstSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                TrustedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                TrustLastUsedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                TrustLabel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KnownBrowsers", x => new { x.UserId, x.BrowserHash });
                table.ForeignKey(
                    name: "FK_KnownBrowsers_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SignInAlertLimits",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                WindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                SentCount = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInAlertLimits", x => x.UserId);
                table.ForeignKey(
                    name: "FK_SignInAlertLimits_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SignInCodes",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                CodeHash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                KeyProtected = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                ConsumedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                IssuedCount = table.Column<int>(type: "integer", nullable: false),
                IssueWindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                AccessStamp = table.Column<Guid>(type: "uuid", nullable: false),
                DailyCount = table.Column<int>(type: "integer", nullable: false),
                DailyWindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInCodes", x => x.UserId);
                table.ForeignKey(
                    name: "FK_SignInCodes_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TwoFactorDisableLinks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: true),
                SecretHash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                IssuedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                UsedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TwoFactorDisableLinks", x => x.Id);
                table.ForeignKey(
                    name: "FK_TwoFactorDisableLinks_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TwoFactorDisableRequests",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                DeadlineAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                HalfReminderAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                FinalReminderAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                HalfReminderSentAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                FinalReminderSentAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                CancelledAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                ExecutedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TwoFactorDisableRequests", x => x.Id);
                table.ForeignKey(
                    name: "FK_TwoFactorDisableRequests_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TwoFactorRecoveryCodes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                CodeHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                UsedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TwoFactorRecoveryCodes", x => x.Id);
                table.ForeignKey(
                    name: "FK_TwoFactorRecoveryCodes_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserDeniedModules",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Module = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserDeniedModules", x => new { x.UserId, x.Module });
                table.ForeignKey(
                    name: "FK_UserDeniedModules_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserPreferences",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Theme = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Language = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                EmailNotifications = table.Column<bool>(type: "boolean", nullable: false),
                TextScale = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserPreferences", x => x.UserId);
                table.CheckConstraint("CK_UserPreferences_Language", " \"Language\" IN ('pl', 'en') ");
                table.CheckConstraint("CK_UserPreferences_TextScale", " \"TextScale\" IN ('sm', 'md', 'lg', 'xl') ");
                table.CheckConstraint("CK_UserPreferences_Theme", " \"Theme\" IN ('light', 'dark', 'system') ");
                table.ForeignKey(
                    name: "FK_UserPreferences_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserSessions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Browser = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Os = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Device = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                UserAgent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                IpAddress = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                EndsAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                RevokedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserSessions", x => x.Id);
                table.CheckConstraint("CK_UserSessions_Device", "\"Device\" IN ('desktop', 'mobile', 'tablet')");
                table.CheckConstraint("CK_UserSessions_Method", "\"Method\" IN ('password', 'google', 'email-code')");
                table.ForeignKey(
                    name: "FK_UserSessions_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RefreshTokens",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                TokenHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                RememberMe = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                FamilyExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ReplacedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                ReplacedById = table.Column<Guid>(type: "uuid", nullable: true),
                RevokedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RefreshTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_RefreshTokens_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_RefreshTokens_UserSessions_FamilyId",
                    column: x => x.FamilyId,
                    principalTable: "UserSessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AdminAuditEntries_TargetUserId_At_Id",
            table: "AdminAuditEntries",
            columns: new[] { "TargetUserId", "At", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_GoogleLinkRequests_ExpiresAt",
            table: "GoogleLinkRequests",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_GoogleLinkRequests_UserId",
            table: "GoogleLinkRequests",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_Identities_AccessChangedAt",
            table: "Identities",
            column: "AccessChangedAt");

        migrationBuilder.CreateIndex(
            name: "IX_Identities_CreatedAt_Id",
            table: "Identities",
            columns: new[] { "CreatedAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Identities_DeletedAt",
            table: "Identities",
            column: "DeletedAt");

        migrationBuilder.CreateIndex(
            name: "IX_Identities_Email",
            table: "Identities",
            column: "Email",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Identities_GoogleSubject",
            table: "Identities",
            column: "GoogleSubject",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Identities_RoleId",
            table: "Identities",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "IX_InboxState_Delivered",
            table: "InboxState",
            column: "Delivered");

        migrationBuilder.CreateIndex(
            name: "IX_KnownBrowsers_LastSeenAt",
            table: "KnownBrowsers",
            column: "LastSeenAt");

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
            name: "IX_RefreshTokens_ExpiresAt",
            table: "RefreshTokens",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_FamilyId",
            table: "RefreshTokens",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_TokenHash",
            table: "RefreshTokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_UserId",
            table: "RefreshTokens",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_Roles_Name",
            table: "Roles",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SignInCodeRequests_ExpiresAt",
            table: "SignInCodeRequests",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_SignInCodes_ExpiresAt",
            table: "SignInCodes",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_SignUpCounters_WindowStartedAt",
            table: "SignUpCounters",
            column: "WindowStartedAt");

        migrationBuilder.CreateIndex(
            name: "IX_SignUpTickets_ExpiresAt",
            table: "SignUpTickets",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_SignUpTickets_RequestId",
            table: "SignUpTickets",
            column: "RequestId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SignUpTickets_SecretHash",
            table: "SignUpTickets",
            column: "SecretHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TwoFactorDisableLinks_ExpiresAt",
            table: "TwoFactorDisableLinks",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_TwoFactorDisableLinks_SecretHash",
            table: "TwoFactorDisableLinks",
            column: "SecretHash",
            unique: true,
            filter: "\"SecretHash\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_TwoFactorDisableLinks_UserId_Kind_CreatedAt",
            table: "TwoFactorDisableLinks",
            columns: new[] { "UserId", "Kind", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_TwoFactorDisableRequests_State_DeadlineAt",
            table: "TwoFactorDisableRequests",
            columns: new[] { "State", "DeadlineAt" });

        migrationBuilder.CreateIndex(
            name: "IX_TwoFactorDisableRequests_UserId_CreatedAt",
            table: "TwoFactorDisableRequests",
            columns: new[] { "UserId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "UX_TwoFactorDisableRequests_Pending",
            table: "TwoFactorDisableRequests",
            column: "UserId",
            unique: true,
            filter: "\"State\" = 'Pending'");

        migrationBuilder.CreateIndex(
            name: "IX_TwoFactorRecoveryCodes_UserId",
            table: "TwoFactorRecoveryCodes",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_UserSessions_EndsAt",
            table: "UserSessions",
            column: "EndsAt");

        migrationBuilder.CreateIndex(
            name: "IX_UserSessions_UserId",
            table: "UserSessions",
            column: "UserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AdminAuditEntries");

        migrationBuilder.DropTable(
            name: "DashboardLayouts");

        migrationBuilder.DropTable(
            name: "DataProtectionKeys");

        migrationBuilder.DropTable(
            name: "GoogleLinkRequests");

        migrationBuilder.DropTable(
            name: "KnownBrowsers");

        migrationBuilder.DropTable(
            name: "OutboxMessage");

        migrationBuilder.DropTable(
            name: "RefreshTokens");

        migrationBuilder.DropTable(
            name: "SignInAlertLimits");

        migrationBuilder.DropTable(
            name: "SignInAttempts");

        migrationBuilder.DropTable(
            name: "SignInCodeRequests");

        migrationBuilder.DropTable(
            name: "SignInCodes");

        migrationBuilder.DropTable(
            name: "SignUpCounters");

        migrationBuilder.DropTable(
            name: "SignUpTickets");

        migrationBuilder.DropTable(
            name: "TwoFactorDisableLinks");

        migrationBuilder.DropTable(
            name: "TwoFactorDisableRequests");

        migrationBuilder.DropTable(
            name: "TwoFactorRecoveryCodes");

        migrationBuilder.DropTable(
            name: "UserDeniedModules");

        migrationBuilder.DropTable(
            name: "UserPreferences");

        migrationBuilder.DropTable(
            name: "InboxState");

        migrationBuilder.DropTable(
            name: "OutboxState");

        migrationBuilder.DropTable(
            name: "UserSessions");

        migrationBuilder.DropTable(
            name: "Identities");

        migrationBuilder.DropTable(
            name: "Roles");

        migrationBuilder.DropSequence(
            name: "SignInReservationNumbers");
    }
}
