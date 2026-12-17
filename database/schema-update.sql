-- Idempotent schema update for production.
-- Adds missing columns and widens project alert type. Existing rows stay in place.
-- Safe to run more than once.

BEGIN;

ALTER TABLE auth.tbl_role_permissions
    ADD COLUMN IF NOT EXISTS "DefaultCanManage" smallint NOT NULL DEFAULT 0;
ALTER TABLE auth.tbl_role_permissions
    ADD COLUMN IF NOT EXISTS "DefaultCanView" smallint NOT NULL DEFAULT 0;

ALTER TABLE project.tbl_project_alerts
    ALTER COLUMN "AlertType" TYPE character varying(100);

ALTER TABLE resource.tbl_employees
    ADD COLUMN IF NOT EXISTS "OriginalRole" character varying(80);

ALTER TABLE action.tbl_notifications
    ADD COLUMN IF NOT EXISTS "NotificationNumber" integer;
ALTER TABLE action.tbl_notifications
    ADD COLUMN IF NOT EXISTS "ServiceEscalationId" uuid;

CREATE SEQUENCE IF NOT EXISTS action.tbl_notifications_number_seq;

WITH ranked AS (
    SELECT "Id",
           COALESCE((SELECT MAX("NotificationNumber") FROM action.tbl_notifications), 0)
           + ROW_NUMBER() OVER (ORDER BY "CreatedAtUtc" ASC, "Id" ASC) AS rn
    FROM action.tbl_notifications
    WHERE "NotificationNumber" IS NULL
)
UPDATE action.tbl_notifications n
SET "NotificationNumber" = r.rn
FROM ranked r
WHERE n."Id" = r."Id";

SELECT setval(
    'action.tbl_notifications_number_seq',
    COALESCE((SELECT MAX("NotificationNumber") FROM action.tbl_notifications), 0) + 1,
    false);

ALTER TABLE action.tbl_notifications
    ALTER COLUMN "NotificationNumber" SET DEFAULT nextval('action.tbl_notifications_number_seq');
ALTER TABLE action.tbl_notifications
    ALTER COLUMN "NotificationNumber" SET NOT NULL;

CREATE INDEX IF NOT EXISTS "IX_tbl_notifications_ServiceEscalationId"
    ON action.tbl_notifications ("ServiceEscalationId");

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_tbl_notifications_tbl_project_service_escalations'
    ) THEN
        ALTER TABLE action.tbl_notifications
            ADD CONSTRAINT "FK_tbl_notifications_tbl_project_service_escalations"
            FOREIGN KEY ("ServiceEscalationId")
            REFERENCES project.tbl_project_service_escalations ("Id")
            ON DELETE SET NULL;
    END IF;
END $$;

INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
SELECT '20261122074055_WidenProjectAlertType', '10.0.4'
WHERE NOT EXISTS (
    SELECT 1 FROM public."__EFMigrationsHistory"
    WHERE "MigrationId" = '20261122074055_WidenProjectAlertType'
);

ALTER TABLE project.tbl_project_team_members
    ADD COLUMN IF NOT EXISTS "IsCurrentlyWorking" boolean NOT NULL DEFAULT true;

ALTER TABLE project.tbl_resource_allocation_requests
    ADD COLUMN IF NOT EXISTS "RequiresPmoApproval" boolean NOT NULL DEFAULT false;

ALTER TABLE master.mst_contact_types
    ADD COLUMN IF NOT EXISTS "Description" character varying(300);

CREATE TABLE IF NOT EXISTS master.mst_screen_options (
    "Id" uuid NOT NULL,
    "Category" character varying(80) NOT NULL,
    "Name" character varying(200) NOT NULL,
    "ParentName" character varying(200) NOT NULL DEFAULT '',
    "SortOrder" integer NOT NULL DEFAULT 0,
    "IsActive" boolean NOT NULL DEFAULT true,
    "CreatedAtUtc" timestamp with time zone NOT NULL DEFAULT now(),
    "UpdatedAtUtc" timestamp with time zone,
    "CreatedBy" uuid,
    "UpdatedBy" uuid,
    "DeletedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_mst_screen_options" PRIMARY KEY ("Id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_mst_screen_options_Category_Name_Parent"
    ON master.mst_screen_options ("Category", "Name", "ParentName")
    WHERE "DeletedAtUtc" IS NULL;

CREATE TABLE IF NOT EXISTS master.mst_reporting_hierarchy (
    "Id" uuid NOT NULL,
    "RoleKey" character varying(80) NOT NULL,
    "MatchType" character varying(30) NOT NULL DEFAULT 'Role',
    "DisplayName" character varying(120) NOT NULL,
    "TierRank" integer NOT NULL,
    "AllowedManagerRoles" character varying(500) NOT NULL DEFAULT '',
    "Scope" character varying(60) NOT NULL DEFAULT 'DepartmentAndSubDepartment',
    "RequiresReportingManager" boolean NOT NULL DEFAULT true,
    "SortOrder" integer NOT NULL DEFAULT 0,
    "IsActive" boolean NOT NULL DEFAULT true,
    "CreatedAtUtc" timestamp with time zone NOT NULL DEFAULT now(),
    "UpdatedAtUtc" timestamp with time zone,
    "CreatedBy" uuid,
    "UpdatedBy" uuid,
    "DeletedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_mst_reporting_hierarchy" PRIMARY KEY ("Id")
);

ALTER TABLE master.mst_reporting_hierarchy
    ADD COLUMN IF NOT EXISTS "MatchType" character varying(30) NOT NULL DEFAULT 'Role';

CREATE UNIQUE INDEX IF NOT EXISTS "IX_mst_reporting_hierarchy_RoleKey"
    ON master.mst_reporting_hierarchy ("RoleKey")
    WHERE "DeletedAtUtc" IS NULL;

INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
SELECT '20261123140000_AddAllocationWorkingAndPmoRoute', '10.0.4'
WHERE NOT EXISTS (
    SELECT 1 FROM public."__EFMigrationsHistory"
    WHERE "MigrationId" = '20261123140000_AddAllocationWorkingAndPmoRoute'
);

-- Baseline View+Manage on Projects & Project Detail for Sales Manager and Sales team member
UPDATE auth.tbl_role_permissions rp
SET "CanView" = 1,
    "CanManage" = 1,
    "DefaultCanView" = 1,
    "DefaultCanManage" = 1,
    "UpdatedAtUtc" = now()
FROM auth.tbl_roles r
WHERE rp."RoleId" = r."Id"
  AND r."Name" IN ('Sales Manager', 'Sales team member')
  AND rp."ItemId" IN (
      '168b1296-de6a-4f9e-a3b9-617b83863736'::uuid,
      'b8f7c125-0e5b-4e3d-98e3-542638fa0b21'::uuid
  );

INSERT INTO auth.tbl_role_permissions (
    "Id", "RoleId", "ItemId", "ItemType",
    "CanView", "CanManage", "DefaultCanView", "DefaultCanManage",
    "CreatedAtUtc"
)
SELECT
    md5(r."Id"::text || ':' || v."ItemId"::text)::uuid,
    r."Id",
    v."ItemId",
    v."ItemType",
    1, 1, 1, 1,
    now()
FROM auth.tbl_roles r
CROSS JOIN (
    VALUES
        ('168b1296-de6a-4f9e-a3b9-617b83863736'::uuid, 'module'),
        ('b8f7c125-0e5b-4e3d-98e3-542638fa0b21'::uuid, 'submodule')
) AS v("ItemId", "ItemType")
WHERE r."Name" IN ('Sales Manager', 'Sales team member')
  AND NOT EXISTS (
      SELECT 1 FROM auth.tbl_role_permissions rp
      WHERE rp."RoleId" = r."Id" AND rp."ItemId" = v."ItemId"
  );

-- Customer Engagement Manager / Sales Manager HOD approval requests
CREATE TABLE IF NOT EXISTS customer.tbl_manager_change_requests (
    "Id" uuid NOT NULL PRIMARY KEY,
    "ClientId" uuid NOT NULL REFERENCES customer.tbl_clients ("Id") ON DELETE CASCADE,
    "ClientName" character varying(255) NOT NULL,
    "ClientCode" character varying(20),
    "ManagerRole" character varying(50) NOT NULL,
    "OldManagerEmployeeId" uuid,
    "OldManagerName" character varying(150),
    "NewManagerEmployeeId" uuid NOT NULL,
    "NewManagerName" character varying(150) NOT NULL,
    "RequesterEmployeeId" uuid,
    "RequesterName" character varying(150) NOT NULL,
    "ReportingManagerId" uuid,
    "ReportingManagerName" character varying(150),
    "ActionedByEmployeeId" uuid,
    "ActionedByName" character varying(150),
    "ActionedAtUtc" timestamp with time zone,
    "Status" character varying(30) NOT NULL DEFAULT 'Pending',
    "RequestComment" character varying(1000),
    "ActionComment" character varying(1000),
    "LastEodReminderSentAtUtc" timestamp with time zone,
    "HistoryJson" text NOT NULL DEFAULT '[]',
    "CommentsJson" text NOT NULL DEFAULT '[]',
    "CreatedAtUtc" timestamp with time zone NOT NULL DEFAULT now(),
    "UpdatedAtUtc" timestamp with time zone,
    "CreatedBy" uuid,
    "UpdatedBy" uuid,
    "DeletedAtUtc" timestamp with time zone
);

ALTER TABLE customer.tbl_manager_change_requests
    ADD COLUMN IF NOT EXISTS "LastEodReminderSentAtUtc" timestamp with time zone;

CREATE INDEX IF NOT EXISTS "IX_tbl_manager_change_requests_ClientId"
    ON customer.tbl_manager_change_requests ("ClientId");

CREATE INDEX IF NOT EXISTS "IX_tbl_manager_change_requests_Status_CreatedAtUtc"
    ON customer.tbl_manager_change_requests ("Status", "CreatedAtUtc");

-- Resource Allocation Reporting Manager EOD reminder tracking
ALTER TABLE project.tbl_resource_allocation_requests
    ADD COLUMN IF NOT EXISTS "LastEodReminderSentAtUtc" timestamp with time zone;

-- Team Dashboard tab naming convention updates (preserve codes and permissions)
UPDATE master.mst_tabs SET "Name" = 'My Peers' WHERE "Code" = 'my-team' AND "Name" = 'My Team';
UPDATE master.mst_tabs SET "Name" = 'Direct Reportees' WHERE "Code" = 'my-reportees' AND "Name" = 'My Reportees';

-- Project -> WBS -> Billing Status independent permission tab
INSERT INTO master.mst_tabs (
    "Id", "Code", "Name", "SortOrder", "IsActive", "TabId", "CreatedAtUtc"
)
SELECT
    'c1a11111-0004-4000-8000-000000000001'::uuid,
    'wbs-billing-status',
    'Billing Status',
    10,
    true,
    'c1a11111-0001-4000-8000-000000000002'::uuid,
    now()
WHERE EXISTS (
    SELECT 1 FROM master.mst_tabs
    WHERE "Id" = 'c1a11111-0001-4000-8000-000000000002'::uuid
)
AND NOT EXISTS (
    SELECT 1 FROM master.mst_tabs
    WHERE "Id" = 'c1a11111-0004-4000-8000-000000000001'::uuid
       OR lower("Code") = 'wbs-billing-status'
);

INSERT INTO auth.tbl_role_permissions (
    "Id", "RoleId", "ItemId", "ItemType",
    "CanView", "CanManage", "DefaultCanView", "DefaultCanManage",
    "CreatedAtUtc"
)
SELECT
    md5(r."Id"::text || ':c1a11111-0004-4000-8000-000000000001')::uuid,
    r."Id",
    'c1a11111-0004-4000-8000-000000000001'::uuid,
    'tab',
    1,
    CASE WHEN lower(r."Name") = 'accounts' THEN 1 ELSE 0 END,
    1,
    CASE WHEN lower(r."Name") = 'accounts' THEN 1 ELSE 0 END,
    now()
FROM auth.tbl_roles r
WHERE r."DeletedAtUtc" IS NULL
  AND r."IsActive" = true
  AND lower(r."Name") <> 'admin'
  AND NOT EXISTS (
      SELECT 1 FROM auth.tbl_role_permissions rp
      WHERE rp."ItemId" = 'c1a11111-0004-4000-8000-000000000001'::uuid
  )
  AND (
      lower(r."Name") = 'accounts'
      OR EXISTS (
          SELECT 1 FROM auth.tbl_role_permissions wbs
          WHERE wbs."RoleId" = r."Id"
            AND wbs."ItemId" = 'c1a11111-0001-4000-8000-000000000002'::uuid
            AND (wbs."CanView" = 1 OR wbs."CanManage" = 1)
      )
  );

COMMIT;
