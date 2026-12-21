SET NAMES utf8mb4;

CREATE TABLE IF NOT EXISTS `Reporting_DataSource`
(
	`WorkspaceId` varchar(32)  NOT NULL COMMENT '工作区标识',
	`SourceId`    varchar(128) NOT NULL COMMENT '数据源标识，在工作区内唯一',
	`Driver`      varchar(64)  NOT NULL COMMENT '数据驱动名称',
	PRIMARY KEY (`WorkspaceId`, `SourceId`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin COMMENT='报表数据源目录';
