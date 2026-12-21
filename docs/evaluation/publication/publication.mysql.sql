-- 第 77 稿的隔离读取实验。仅含被测列，不作建库脚本。
CREATE TABLE `Reporting_Report` (
	`WorkspaceId` VARCHAR(32) NOT NULL,
	`ReportId` VARCHAR(128) NOT NULL,
	`DraftVersion` BIGINT NOT NULL,
	`DraftDigest` VARBINARY(32) NOT NULL,
	`DraftFormat` VARCHAR(4) NOT NULL,
	`DraftContent` LONGBLOB NOT NULL CHECK(OCTET_LENGTH(`DraftContent`) BETWEEN 1 AND 1048576),
	PRIMARY KEY(`WorkspaceId`, `ReportId`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin;

CREATE TABLE `Reporting_ReportPublication` (
	`WorkspaceId` VARCHAR(32) NOT NULL,
	`ReportId` VARCHAR(128) NOT NULL,
	`PublicationVersion` INTEGER NOT NULL,
	`DefinitionDigest` VARBINARY(32) NOT NULL,
	`DependencyDigest` VARBINARY(32) NOT NULL,
	`EngineVersion` VARCHAR(64) NOT NULL,
	`Format` VARCHAR(4) NOT NULL,
	`Content` LONGBLOB NOT NULL CHECK(OCTET_LENGTH(`Content`) BETWEEN 1 AND 1048576),
	PRIMARY KEY(`WorkspaceId`, `ReportId`),
	FOREIGN KEY(`WorkspaceId`, `ReportId`) REFERENCES `Reporting_Report`(`WorkspaceId`, `ReportId`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin;

CREATE TABLE `Reporting_ReportDependency` (
	`WorkspaceId` VARCHAR(32) NOT NULL,
	`ReportId` VARCHAR(128) NOT NULL,
	`Kind` SMALLINT NOT NULL,
	`DependencyId` VARCHAR(256) NOT NULL,
	`DependencyRevision` INTEGER NOT NULL,
	`Digest` VARBINARY(32) NOT NULL,
	PRIMARY KEY(`WorkspaceId`, `ReportId`, `Kind`, `DependencyId`, `DependencyRevision`),
	FOREIGN KEY(`WorkspaceId`, `ReportId`) REFERENCES `Reporting_ReportPublication`(`WorkspaceId`, `ReportId`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin;

CREATE TABLE `Reporting_ReportDependencyUse` (
	`WorkspaceId` VARCHAR(32) NOT NULL,
	`ReportId` VARCHAR(128) NOT NULL,
	`Ordinal` INTEGER NOT NULL,
	`Kind` SMALLINT NOT NULL,
	`DependencyId` VARCHAR(256) NOT NULL,
	`DependencyRevision` INTEGER NOT NULL,
	`Path` LONGBLOB NOT NULL CHECK(OCTET_LENGTH(`Path`) BETWEEN 1 AND 16384),
	`PathDigest` VARBINARY(32) NOT NULL,
	UNIQUE(`WorkspaceId`, `ReportId`, `Kind`, `PathDigest`),
	PRIMARY KEY(`WorkspaceId`, `ReportId`, `Ordinal`),
	FOREIGN KEY(`WorkspaceId`, `ReportId`, `Kind`, `DependencyId`, `DependencyRevision`) REFERENCES `Reporting_ReportDependency`(`WorkspaceId`, `ReportId`, `Kind`, `DependencyId`, `DependencyRevision`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin;
