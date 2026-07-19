using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CnetPanel.Supervisor.Daemon.Data.Migrations;

[DbContext(typeof(NetPanelDbContext))]
[Migration("20260717010000_Plan2DomainModel")]
public partial class Plan2DomainModel : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE "Apps" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Apps" PRIMARY KEY,
                "Version" INTEGER NOT NULL, "Name" TEXT NOT NULL, "Type" INTEGER NOT NULL, "Enabled" INTEGER NOT NULL,
                "ExecPath" TEXT NOT NULL, "ArgumentsJson" TEXT NOT NULL, "WorkingDirectory" TEXT NOT NULL,
                "AspNetCoreEnvironment" TEXT NOT NULL, "ListenPort" INTEGER NOT NULL, "RunAsUser" TEXT NOT NULL,
                "DotnetRoot" TEXT NULL, "RestartPolicy" INTEGER NOT NULL, "MaxRestarts" INTEGER NOT NULL,
                "RestartBackoffBaseMs" INTEGER NOT NULL, "RestartBackoffMaxMs" INTEGER NOT NULL,
                "GracefulStopTimeoutSec" INTEGER NOT NULL, "HealthCheckUrl" TEXT NULL,
                "HealthCheckIntervalSec" INTEGER NOT NULL, "ReadinessFailureThreshold" INTEGER NOT NULL,
                "CpuLimitPercent" INTEGER NULL, "MemoryLimitMb" INTEGER NULL, "EnableHttps" INTEGER NOT NULL,
                "UpstreamTarget" TEXT NOT NULL, "UnavailableRouteMode" INTEGER NOT NULL, "ArtifactMode" TEXT NULL,
                "ArtifactRid" TEXT NULL, "ArtifactTfm" TEXT NULL, "ArtifactArch" TEXT NULL, "ArtifactInspectedAtUtc" TEXT NULL
            );
            CREATE UNIQUE INDEX "IX_Apps_Name" ON "Apps" ("Name");
            CREATE UNIQUE INDEX "IX_Apps_ListenPort" ON "Apps" ("ListenPort");
            CREATE TABLE "AppEnvVars" (
                "AppId" TEXT NOT NULL, "Key" TEXT NOT NULL, "Value" TEXT NOT NULL,
                CONSTRAINT "PK_AppEnvVars" PRIMARY KEY ("AppId", "Key"),
                CONSTRAINT "FK_AppEnvVars_Apps_AppId" FOREIGN KEY ("AppId") REFERENCES "Apps" ("Id") ON DELETE CASCADE
            );
            CREATE TABLE "AppSecrets" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_AppSecrets" PRIMARY KEY, "AppId" TEXT NOT NULL,
                "Name" TEXT NOT NULL, "EncryptedValue" BLOB NOT NULL, "FileName" TEXT NOT NULL, "UpdatedAtUtc" TEXT NOT NULL,
                CONSTRAINT "FK_AppSecrets_Apps_AppId" FOREIGN KEY ("AppId") REFERENCES "Apps" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX "IX_AppSecrets_AppId_Name" ON "AppSecrets" ("AppId", "Name");
            CREATE TABLE "AppDomains" (
                "AppId" TEXT NOT NULL, "Domain" TEXT NOT NULL,
                CONSTRAINT "PK_AppDomains" PRIMARY KEY ("AppId", "Domain"),
                CONSTRAINT "FK_AppDomains_Apps_AppId" FOREIGN KEY ("AppId") REFERENCES "Apps" ("Id") ON DELETE CASCADE
            );
            CREATE TABLE "AppRuntimeState" (
                "AppId" TEXT NOT NULL CONSTRAINT "PK_AppRuntimeState" PRIMARY KEY, "UnitName" TEXT NOT NULL,
                "MainPid" INTEGER NOT NULL, "LastState" INTEGER NOT NULL, "RestartCount" INTEGER NOT NULL,
                "LastExitCode" INTEGER NULL, "LastStartedAtUtc" TEXT NULL, "LastReadyAtUtc" TEXT NULL,
                CONSTRAINT "FK_AppRuntimeState_Apps_AppId" FOREIGN KEY ("AppId") REFERENCES "Apps" ("Id") ON DELETE CASCADE
            );
            CREATE TABLE "AuditLogs" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_AuditLogs" PRIMARY KEY, "UserId" TEXT NOT NULL, "Action" TEXT NOT NULL,
                "TargetAppId" TEXT NULL, "Detail" TEXT NOT NULL, "TimestampUtc" TEXT NOT NULL, "SourceIp" TEXT NULL
            );
            CREATE INDEX "IX_AuditLogs_TimestampUtc" ON "AuditLogs" ("TimestampUtc");
            CREATE TABLE "Users" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY, "Username" TEXT NOT NULL,
                "PasswordHash" TEXT NOT NULL, "EncryptedTotpSecret" BLOB NULL, "Role" INTEGER NOT NULL, "IsLocked" INTEGER NOT NULL
            );
            CREATE UNIQUE INDEX "IX_Users_Username" ON "Users" ("Username");
            CREATE TABLE "LoginAttempts" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_LoginAttempts" PRIMARY KEY, "Username" TEXT NOT NULL,
                "SourceIp" TEXT NOT NULL, "Success" INTEGER NOT NULL, "TimestampUtc" TEXT NOT NULL
            );
            CREATE INDEX "IX_LoginAttempts_Username_TimestampUtc" ON "LoginAttempts" ("Username", "TimestampUtc");
            CREATE TABLE "DnsProviders" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_DnsProviders" PRIMARY KEY, "Type" INTEGER NOT NULL, "Name" TEXT NOT NULL,
                "EncryptedCredentials" BLOB NOT NULL, "Version" INTEGER NOT NULL
            );
            CREATE UNIQUE INDEX "IX_DnsProviders_Name" ON "DnsProviders" ("Name");
            CREATE TABLE "DdnsRecords" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_DdnsRecords" PRIMARY KEY, "Version" INTEGER NOT NULL, "ProviderId" TEXT NOT NULL,
                "Domain" TEXT NOT NULL, "ResourceRecord" TEXT NOT NULL, "TypesJson" TEXT NOT NULL, "Ttl" INTEGER NOT NULL,
                "Enabled" INTEGER NOT NULL, "LastIpv4" TEXT NULL, "LastIpv6" TEXT NULL, "LastUpdatedAtUtc" TEXT NULL, "LastStatus" TEXT NOT NULL,
                CONSTRAINT "FK_DdnsRecords_DnsProviders_ProviderId" FOREIGN KEY ("ProviderId") REFERENCES "DnsProviders" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX "IX_DdnsRecords_ProviderId_Domain_ResourceRecord" ON "DdnsRecords" ("ProviderId", "Domain", "ResourceRecord");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TABLE "DdnsRecords"; DROP TABLE "DnsProviders"; DROP TABLE "LoginAttempts"; DROP TABLE "Users";
            DROP TABLE "AuditLogs"; DROP TABLE "AppRuntimeState"; DROP TABLE "AppDomains"; DROP TABLE "AppSecrets";
            DROP TABLE "AppEnvVars"; DROP TABLE "Apps";
            """);
    }
}
