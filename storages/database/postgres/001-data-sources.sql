CREATE TABLE IF NOT EXISTS "Reporting_DataSource"
(
	"WorkspaceId" varchar(32)  NOT NULL COLLATE "C",
	"SourceId"    varchar(128) NOT NULL COLLATE "C",
	"Driver"      varchar(64)  NOT NULL COLLATE "C",
	PRIMARY KEY ("WorkspaceId", "SourceId")
);

COMMENT ON TABLE "Reporting_DataSource" IS '报表数据源目录';
COMMENT ON COLUMN "Reporting_DataSource"."WorkspaceId" IS '工作区标识';
COMMENT ON COLUMN "Reporting_DataSource"."SourceId"    IS '数据源标识，在工作区内唯一';
COMMENT ON COLUMN "Reporting_DataSource"."Driver"      IS '数据驱动名称';
