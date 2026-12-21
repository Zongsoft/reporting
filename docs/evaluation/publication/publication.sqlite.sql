-- 第 75 至 77 稿的 SQLite 评审夹具，不作建库脚本。
PRAGMA journal_mode=WAL;
CREATE TABLE Reporting_Report (
	WorkspaceId TEXT NOT NULL,
	ReportId TEXT NOT NULL,
	DraftVersion INTEGER NOT NULL,
	DraftDigest BLOB NOT NULL,
	DraftFormat TEXT NOT NULL,
	DraftContent BLOB NOT NULL CHECK(length(DraftContent) BETWEEN 1 AND 1048576),
	PRIMARY KEY(WorkspaceId, ReportId)
);

CREATE TABLE Reporting_ReportPublication (
	WorkspaceId TEXT NOT NULL,
	ReportId TEXT NOT NULL,
	PublicationVersion INTEGER NOT NULL,
	DefinitionDigest BLOB NOT NULL,
	DependencyDigest BLOB NOT NULL,
	EngineVersion TEXT NOT NULL,
	Format TEXT NOT NULL,
	Content BLOB NOT NULL CHECK(length(Content) BETWEEN 1 AND 1048576),
	PRIMARY KEY(WorkspaceId, ReportId),
	FOREIGN KEY(WorkspaceId, ReportId) REFERENCES Reporting_Report(WorkspaceId, ReportId)
);

CREATE TABLE Reporting_ReportDependency (
	WorkspaceId TEXT NOT NULL,
	ReportId TEXT NOT NULL,
	Kind INTEGER NOT NULL,
	DependencyId TEXT NOT NULL,
	DependencyRevision INTEGER NOT NULL,
	Digest BLOB NOT NULL,
	PRIMARY KEY(WorkspaceId, ReportId, Kind, DependencyId, DependencyRevision),
	FOREIGN KEY(WorkspaceId, ReportId) REFERENCES Reporting_ReportPublication(WorkspaceId, ReportId)
);

CREATE TABLE Reporting_ReportDependencyUse (
	WorkspaceId TEXT NOT NULL,
	ReportId TEXT NOT NULL,
	Ordinal INTEGER NOT NULL,
	Kind INTEGER NOT NULL,
	DependencyId TEXT NOT NULL,
	DependencyRevision INTEGER NOT NULL,
	Path BLOB NOT NULL CHECK(length(Path) BETWEEN 1 AND 16384),
	PathDigest BLOB NOT NULL,
	UNIQUE(WorkspaceId, ReportId, Kind, PathDigest),
	PRIMARY KEY(WorkspaceId, ReportId, Ordinal),
	FOREIGN KEY(WorkspaceId, ReportId, Kind, DependencyId, DependencyRevision) REFERENCES Reporting_ReportDependency(WorkspaceId, ReportId, Kind, DependencyId, DependencyRevision)
);

CREATE TABLE Reporting_ReportReceipt (
	WorkspaceId TEXT NOT NULL,
	ReportId TEXT NOT NULL,
	ActorId TEXT NOT NULL,
	OperationId TEXT NOT NULL,
	DraftVersion INTEGER NOT NULL,
	DraftDigest BLOB NOT NULL,
	ExpectedPublicationVersion INTEGER NOT NULL,
	ExpectedDependencyDigest BLOB,
	PublicationVersion INTEGER NOT NULL,
	DependencyDigest BLOB NOT NULL,
	PublishedTime INTEGER NOT NULL,
	PRIMARY KEY(WorkspaceId, ReportId, ActorId, OperationId),
	FOREIGN KEY(WorkspaceId, ReportId) REFERENCES Reporting_Report(WorkspaceId, ReportId),
	CHECK(PublicationVersion = ExpectedPublicationVersion + 1)
);
