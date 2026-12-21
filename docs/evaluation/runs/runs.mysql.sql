-- Copyright (c) Zongsoft Studio. All rights reserved. Licensed under the MIT License.
-- 第 82 稿隔离实验。枚举与长度仅供验证，不是产品建库脚本。
CREATE TABLE `Reporting_Running` (
	`WorkspaceId` VARCHAR(32) COLLATE utf8mb4_0900_bin NOT NULL,
	`RunId` VARCHAR(32) COLLATE utf8mb4_0900_bin NOT NULL,
	`ReportId` VARCHAR(128) COLLATE utf8mb4_0900_bin NOT NULL,
	`PublicationVersion` INT NOT NULL,
	`ActorId` VARCHAR(128) COLLATE utf8mb4_0900_bin NOT NULL,
	`SubjectId` VARCHAR(128) COLLATE utf8mb4_0900_bin NOT NULL,
	`OperationId` VARCHAR(32) COLLATE utf8mb4_0900_bin NOT NULL,
	`IntentDigest` VARBINARY(32) NOT NULL,
	`Input` MEDIUMBLOB NULL,
	`SubmittedTime` BIGINT NOT NULL,
	`Deadline` BIGINT NOT NULL,
	`ExecutionTime` BIGINT NULL,
	`CompletedTime` BIGINT NULL,
	`State` SMALLINT NOT NULL,
	`Stage` SMALLINT NULL,
	`Attempt` INT NOT NULL,
	`LeaseId` VARCHAR(32) COLLATE utf8mb4_0900_bin NULL,
	`NextTime` BIGINT NULL,
	`CancellationTime` BIGINT NULL,
	`ErrorCode` VARCHAR(64) COLLATE utf8mb4_0900_bin NULL,
	`SnapshotId` VARCHAR(32) COLLATE utf8mb4_0900_bin NULL,
	`SnapshotExpiry` BIGINT NULL,
	`SnapshotManifest` MEDIUMBLOB NULL,
	PRIMARY KEY (`WorkspaceId`, `RunId`),
	CHECK (`PublicationVersion` > 0 AND `Attempt` >= 0 AND `Deadline` > `SubmittedTime`),
	CHECK (OCTET_LENGTH(`IntentDigest`) = 32),
	CHECK (`State` IN (1,2,3,4,5,6)),
	CHECK ((`Attempt` = 0 AND `ExecutionTime` IS NULL) OR (`Attempt` > 0 AND `ExecutionTime` IS NOT NULL)),
	CHECK ((`State` IN (1,2) AND `NextTime` IS NOT NULL AND `NextTime` <= `Deadline` AND `CompletedTime` IS NULL AND `Input` IS NOT NULL AND OCTET_LENGTH(`Input`) BETWEEN 1 AND 65536)
		OR (`State` IN (3,4,5,6) AND `NextTime` IS NULL AND `CompletedTime` IS NOT NULL AND `Input` IS NULL)),
	CHECK ((`State` = 2 AND `Attempt` > 0 AND `LeaseId` IS NOT NULL AND `Stage` IS NOT NULL AND `Stage` IN (1,2,3,4))
		OR (`State` <> 2 AND `LeaseId` IS NULL AND `Stage` IS NULL)),
	CHECK ((`State` = 5 AND `CancellationTime` IS NOT NULL) OR `State` = 2 OR (`State` NOT IN (2,5) AND `CancellationTime` IS NULL)),
	CHECK ((`State` IN (4,6) AND `ErrorCode` IS NOT NULL) OR (`State` NOT IN (4,6) AND `ErrorCode` IS NULL)),
	CHECK ((`State` = 3 AND `Attempt` > 0 AND `SnapshotId` IS NOT NULL AND `SnapshotExpiry` IS NOT NULL AND `SnapshotExpiry` > `CompletedTime`
		AND `SnapshotManifest` IS NOT NULL AND OCTET_LENGTH(`SnapshotManifest`) BETWEEN 1 AND 1048576)
		OR (`State` <> 3 AND `SnapshotId` IS NULL AND `SnapshotExpiry` IS NULL AND `SnapshotManifest` IS NULL))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_bin;

CREATE UNIQUE INDEX `UX_Reporting_Running_Operation` ON `Reporting_Running` (`WorkspaceId`, `ActorId`, `OperationId`);
CREATE UNIQUE INDEX `UX_Reporting_Running_Snapshot` ON `Reporting_Running` (`WorkspaceId`, `SnapshotId`);
CREATE INDEX `IX_Reporting_Running_NextTime` ON `Reporting_Running` (`WorkspaceId`, `NextTime`, `RunId`);
