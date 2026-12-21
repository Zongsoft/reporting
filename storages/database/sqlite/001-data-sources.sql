-- 报表数据源目录，数据源标识在工作区内唯一。
CREATE TABLE IF NOT EXISTS "Reporting_DataSource"
(
	"WorkspaceId" varchar(32)  NOT NULL CHECK (length("WorkspaceId") <= 32),
	"SourceId"    varchar(128) NOT NULL CHECK (length("SourceId") <= 128),
	"Driver"      varchar(64)  NOT NULL CHECK (length("Driver") <= 64),
	PRIMARY KEY ("WorkspaceId", "SourceId")
);
