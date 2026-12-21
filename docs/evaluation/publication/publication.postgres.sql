-- 第 77 稿的隔离读取实验。仅含被测列，不作建库脚本。
CREATE TABLE "Reporting_Report" (
	"WorkspaceId" VARCHAR(32) COLLATE "C" NOT NULL,
	"ReportId" VARCHAR(128) COLLATE "C" NOT NULL,
	"DraftVersion" BIGINT NOT NULL,
	"DraftDigest" BYTEA NOT NULL,
	"DraftFormat" VARCHAR(4) COLLATE "C" NOT NULL,
	"DraftContent" BYTEA NOT NULL CHECK(OCTET_LENGTH("DraftContent") BETWEEN 1 AND 1048576),
	PRIMARY KEY("WorkspaceId", "ReportId")
);

CREATE TABLE "Reporting_ReportPublication" (
	"WorkspaceId" VARCHAR(32) COLLATE "C" NOT NULL,
	"ReportId" VARCHAR(128) COLLATE "C" NOT NULL,
	"PublicationVersion" INTEGER NOT NULL,
	"DefinitionDigest" BYTEA NOT NULL,
	"DependencyDigest" BYTEA NOT NULL,
	"EngineVersion" VARCHAR(64) COLLATE "C" NOT NULL,
	"Format" VARCHAR(4) COLLATE "C" NOT NULL,
	"Content" BYTEA NOT NULL CHECK(OCTET_LENGTH("Content") BETWEEN 1 AND 1048576),
	PRIMARY KEY("WorkspaceId", "ReportId"),
	FOREIGN KEY("WorkspaceId", "ReportId") REFERENCES "Reporting_Report"("WorkspaceId", "ReportId")
);

CREATE TABLE "Reporting_ReportDependency" (
	"WorkspaceId" VARCHAR(32) COLLATE "C" NOT NULL,
	"ReportId" VARCHAR(128) COLLATE "C" NOT NULL,
	"Kind" SMALLINT NOT NULL,
	"DependencyId" VARCHAR(256) COLLATE "C" NOT NULL,
	"DependencyRevision" INTEGER NOT NULL,
	"Digest" BYTEA NOT NULL,
	PRIMARY KEY("WorkspaceId", "ReportId", "Kind", "DependencyId", "DependencyRevision"),
	FOREIGN KEY("WorkspaceId", "ReportId") REFERENCES "Reporting_ReportPublication"("WorkspaceId", "ReportId")
);

CREATE TABLE "Reporting_ReportDependencyUse" (
	"WorkspaceId" VARCHAR(32) COLLATE "C" NOT NULL,
	"ReportId" VARCHAR(128) COLLATE "C" NOT NULL,
	"Ordinal" INTEGER NOT NULL,
	"Kind" SMALLINT NOT NULL,
	"DependencyId" VARCHAR(256) COLLATE "C" NOT NULL,
	"DependencyRevision" INTEGER NOT NULL,
	"Path" BYTEA NOT NULL CHECK(OCTET_LENGTH("Path") BETWEEN 1 AND 16384),
	"PathDigest" BYTEA NOT NULL,
	UNIQUE("WorkspaceId", "ReportId", "Kind", "PathDigest"),
	PRIMARY KEY("WorkspaceId", "ReportId", "Ordinal"),
	FOREIGN KEY("WorkspaceId", "ReportId", "Kind", "DependencyId", "DependencyRevision") REFERENCES "Reporting_ReportDependency"("WorkspaceId", "ReportId", "Kind", "DependencyId", "DependencyRevision")
);
