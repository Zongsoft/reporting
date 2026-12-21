-- Copyright (c) Zongsoft Studio. All rights reserved.
-- Licensed under the MIT License (see LICENSE).
-- 仅供第 54 稿的独立 SQLite 内存库实验。只保留这三个入口所需的列。
CREATE TABLE "Discussions_Forum"
(
    "SiteId"      INTEGER NOT NULL,
    "ForumId"     INTEGER NOT NULL,
    "GroupId"     INTEGER NOT NULL,
    "Name"        TEXT    NOT NULL,
    "Visibility"  INTEGER NOT NULL,
    PRIMARY KEY ("SiteId", "ForumId")
);

CREATE TABLE "Discussions_ForumUser"
(
    "SiteId"      INTEGER NOT NULL,
    "ForumId"     INTEGER NOT NULL,
    "UserId"      INTEGER NOT NULL,
    "Permission"  INTEGER NOT NULL,
    "IsModerator" INTEGER NOT NULL,
    PRIMARY KEY ("SiteId", "ForumId", "UserId")
);

-- Visibility 依次为 0 隐藏、1 指定、2 站内、3 公开。
INSERT INTO "Discussions_Forum" ("SiteId", "ForumId", "GroupId", "Name", "Visibility") VALUES
    (17, 1, 2, 'public17',     3),
    (17, 2, 2, 'internal17',   2),
    (17, 3, 2, 'permitted17',  1),
    (17, 4, 2, 'restricted17', 1),
    (17, 5, 3, 'hidden17',     0),
    (17, 6, 3, 'mod17',        1),
    (18, 1, 2, 'public18',     3),
    (18, 4, 2, 'private18',    1),
    (18, 7, 3, 'internal18',   2);

-- 站点 18 与 17 存在同号论坛，用于检验成员关联的两个键。
INSERT INTO "Discussions_ForumUser" ("SiteId", "ForumId", "UserId", "Permission", "IsModerator") VALUES
    (17, 3, 42, 1, 0),
    (17, 4, 43, 2, 0),
    (17, 6, 42, 0, 1),
    (18, 4, 42, 1, 0);
