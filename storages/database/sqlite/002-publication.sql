-- Copyright (c) Zongsoft Studio. All rights reserved. Licensed under the MIT License.
-- 单稿目录。SQLite 3.37 及以上，每个连接均须启用外键检查。
-- 工作区内仅一份草稿，主键列按二进制顺序区分大小写。
CREATE TABLE IF NOT EXISTS "Reporting_Report"
(
	"WorkspaceId"  TEXT    NOT NULL CHECK (length("WorkspaceId") = 32 AND instr("WorkspaceId", char(0)) = 0
		AND "WorkspaceId" NOT GLOB '*[^0-9a-f]*' AND "WorkspaceId" <> '00000000000000000000000000000000'),
	"ReportId"     TEXT    NOT NULL CHECK (length("ReportId") BETWEEN 1 AND 128 AND instr("ReportId", char(0)) = 0
		AND "ReportId" GLOB '[A-Za-z_]*' AND "ReportId" NOT GLOB '*[^A-Za-z0-9_./:-]*'),
	"DraftVersion" INTEGER NOT NULL CHECK ("DraftVersion" > 0),
	"DraftDigest"  BLOB    NOT NULL CHECK (length("DraftDigest") = 32),
	"DraftFormat"  TEXT    NOT NULL CHECK ("DraftFormat" IN ('rptj', 'rptx')),
	"DraftContent" BLOB    NOT NULL CHECK (length("DraftContent") BETWEEN 1 AND 1048576),
	PRIMARY KEY ("WorkspaceId", "ReportId")
) STRICT;

-- 尚未发布时没有对应行。发布序号参与条件更新，不参与目录主键。
CREATE TABLE IF NOT EXISTS "Reporting_ReportPublication"
(
	"WorkspaceId"        TEXT    NOT NULL,
	"ReportId"           TEXT    NOT NULL,
	"PublicationVersion" INTEGER NOT NULL CHECK ("PublicationVersion" BETWEEN 1 AND 2147483647),
	"DefinitionDigest"   BLOB    NOT NULL CHECK (length("DefinitionDigest") = 32),
	"DependencyDigest"   BLOB    NOT NULL CHECK (length("DependencyDigest") = 32),
	"EngineVersion"      TEXT    NOT NULL CHECK (length("EngineVersion") BETWEEN 1 AND 64
		AND instr("EngineVersion", char(0)) = 0 AND "EngineVersion" = trim("EngineVersion")),
	"Format"             TEXT    NOT NULL CHECK ("Format" IN ('rptj', 'rptx')),
	"Content"            BLOB    NOT NULL CHECK (length("Content") BETWEEN 1 AND 1048576),
	PRIMARY KEY ("WorkspaceId", "ReportId"),
	FOREIGN KEY ("WorkspaceId", "ReportId") REFERENCES "Reporting_Report" ("WorkspaceId", "ReportId")
) STRICT;

-- 查询批准自带固定身份，以 0 存储空修订。函数和资源使用正修订。
CREATE TABLE IF NOT EXISTS "Reporting_ReportDependency"
(
	"WorkspaceId"        TEXT    NOT NULL,
	"ReportId"           TEXT    NOT NULL,
	"Kind"               INTEGER NOT NULL,
	"DependencyId"       TEXT    NOT NULL CHECK (length("DependencyId") BETWEEN 1 AND 256
		AND instr("DependencyId", char(0)) = 0 AND "DependencyId" = trim("DependencyId")),
	"DependencyRevision" INTEGER NOT NULL,
	"Digest"             BLOB    NOT NULL CHECK (length("Digest") = 32),
	PRIMARY KEY ("WorkspaceId", "ReportId", "Kind", "DependencyId", "DependencyRevision"),
	FOREIGN KEY ("WorkspaceId", "ReportId") REFERENCES "Reporting_ReportPublication" ("WorkspaceId", "ReportId"),
	CHECK (("Kind" = 1 AND "DependencyRevision" = 0) OR ("Kind" IN (2, 3) AND "DependencyRevision" BETWEEN 1 AND 2147483647))
) STRICT;

-- 按工作区和依赖身份反查当前引用者。
CREATE INDEX IF NOT EXISTS "IX_Reporting_ReportDependency_Target"
	ON "Reporting_ReportDependency" ("WorkspaceId", "Kind", "DependencyId", "DependencyRevision", "ReportId");

CREATE TABLE IF NOT EXISTS "Reporting_ReportDependencyUse"
(
	"WorkspaceId"        TEXT    NOT NULL,
	"ReportId"           TEXT    NOT NULL,
	"Ordinal"            INTEGER NOT NULL CHECK ("Ordinal" BETWEEN 0 AND 4095),
	"Kind"               INTEGER NOT NULL,
	"DependencyId"       TEXT    NOT NULL,
	"DependencyRevision" INTEGER NOT NULL,
	"Path"               BLOB    NOT NULL CHECK (length("Path") BETWEEN 1 AND 16384),
	"PathDigest"         BLOB    NOT NULL CHECK (length("PathDigest") = 32),
	PRIMARY KEY ("WorkspaceId", "ReportId", "Ordinal"),
	FOREIGN KEY ("WorkspaceId", "ReportId", "Kind", "DependencyId", "DependencyRevision")
		REFERENCES "Reporting_ReportDependency" ("WorkspaceId", "ReportId", "Kind", "DependencyId", "DependencyRevision")
) STRICT;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_Reporting_ReportDependencyUse_Path"
	ON "Reporting_ReportDependencyUse" ("WorkspaceId", "ReportId", "Kind", "PathDigest");

-- 回执仅保存原始意图与提交事实。未指定的审核摘要必须保留为空。
CREATE TABLE IF NOT EXISTS "Reporting_ReportReceipt"
(
	"WorkspaceId"                TEXT    NOT NULL,
	"ReportId"                   TEXT    NOT NULL,
	"ActorId"                    TEXT    NOT NULL CHECK (length("ActorId") BETWEEN 1 AND 128
		AND instr("ActorId", char(0)) = 0 AND "ActorId" = trim("ActorId")),
	"OperationId"                TEXT    NOT NULL CHECK (length("OperationId") = 32 AND instr("OperationId", char(0)) = 0
		AND "OperationId" NOT GLOB '*[^0-9a-f]*' AND "OperationId" <> '00000000000000000000000000000000'),
	"DraftVersion"               INTEGER NOT NULL CHECK ("DraftVersion" > 0),
	"DraftDigest"                BLOB    NOT NULL CHECK (length("DraftDigest") = 32),
	"ExpectedPublicationVersion" INTEGER NOT NULL CHECK ("ExpectedPublicationVersion" BETWEEN 0 AND 2147483646),
	"ExpectedDependencyDigest"   BLOB,
	"PublicationVersion"         INTEGER NOT NULL CHECK ("PublicationVersion" = "ExpectedPublicationVersion" + 1),
	"DependencyDigest"           BLOB    NOT NULL CHECK (length("DependencyDigest") = 32),
	"PublishedTime"              INTEGER NOT NULL CHECK ("PublishedTime" BETWEEN 1 AND 3155378975999999999),
	PRIMARY KEY ("WorkspaceId", "ReportId", "ActorId", "OperationId"),
	FOREIGN KEY ("WorkspaceId", "ReportId") REFERENCES "Reporting_Report" ("WorkspaceId", "ReportId"),
	CHECK ("ExpectedDependencyDigest" IS NULL OR "ExpectedDependencyDigest" = "DependencyDigest")
) STRICT;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_Reporting_ReportReceipt_Publication"
	ON "Reporting_ReportReceipt" ("WorkspaceId", "ReportId", "PublicationVersion");

-- 审计与发布同事务登记，独立于回执保留。PublishedTime 按 UTC ticks 记录。
CREATE TABLE IF NOT EXISTS "Reporting_ReportAudit"
(
	"WorkspaceId"        TEXT    NOT NULL,
	"ReportId"           TEXT    NOT NULL,
	"ActorId"            TEXT    NOT NULL CHECK (length("ActorId") BETWEEN 1 AND 128
		AND instr("ActorId", char(0)) = 0 AND "ActorId" = trim("ActorId")),
	"OperationId"        TEXT    NOT NULL CHECK (length("OperationId") = 32 AND instr("OperationId", char(0)) = 0
		AND "OperationId" NOT GLOB '*[^0-9a-f]*' AND "OperationId" <> '00000000000000000000000000000000'),
	"PublicationVersion" INTEGER NOT NULL CHECK ("PublicationVersion" BETWEEN 1 AND 2147483647),
	"PublishedTime"      INTEGER NOT NULL CHECK ("PublishedTime" BETWEEN 1 AND 3155378975999999999),
	PRIMARY KEY ("WorkspaceId", "ReportId", "PublicationVersion"),
	FOREIGN KEY ("WorkspaceId", "ReportId") REFERENCES "Reporting_Report" ("WorkspaceId", "ReportId")
) STRICT;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_Reporting_ReportAudit_Operation"
	ON "Reporting_ReportAudit" ("WorkspaceId", "ReportId", "ActorId", "OperationId");
