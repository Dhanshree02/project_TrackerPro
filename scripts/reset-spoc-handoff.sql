-- Reset operational data (customers, projects, resources except Admin, timesheets, action centre)
-- while keeping all Master catalogs, RBAC roles/permissions, reporting hierarchy, and Admin login(s).
-- Usage:
--   docker exec -i pms_uat_db psql -U postgres -d pms_uat -v ON_ERROR_STOP=1 < scripts/reset-spoc-handoff.sql

BEGIN;

DO $$
DECLARE
    admin_count integer;
BEGIN
    SELECT COUNT(*)
    INTO admin_count
    FROM auth.tbl_users u
    JOIN auth.tbl_roles r ON r."Id" = u."RoleId"
    WHERE r."Name" = 'Admin' AND u."DeletedAtUtc" IS NULL AND u."IsActive" = TRUE;

    IF admin_count = 0 THEN
        RAISE EXCEPTION 'No active Admin user found in auth.tbl_users; aborting reset to prevent lockout.';
    END IF;
END $$;

-- 1. Timesheets (RESTRICT FKs to resource.tbl_employees)
DELETE FROM timesheet.tbl_timesheet_entry_days;
DELETE FROM timesheet.tbl_timesheet_entries;
DELETE FROM timesheet.tbl_timesheets;
DELETE FROM timesheet.tbl_team_day_entries;
DELETE FROM timesheet.tbl_team_member_holidays;
DELETE FROM timesheet.tbl_team_member_schedules;

-- 2. Action Centre tasks & notifications
DELETE FROM action.tbl_bucket_tasks;
DELETE FROM action.tbl_notifications;

-- 3. Projects & child tables
DELETE FROM project.log_project_task_assignments;
DELETE FROM project.tbl_project_task_assignments;
DELETE FROM project.tbl_project_tasks;
DELETE FROM project.tbl_project_alerts;
DELETE FROM project.tbl_project_issues;
DELETE FROM project.tbl_project_service_escalation_stakeholders;
DELETE FROM project.tbl_project_service_escalations;
DELETE FROM project.tbl_project_extension_approvers;
DELETE FROM project.tbl_project_extension_requests;
DELETE FROM project.tbl_project_additional_requirements;
DELETE FROM project.tbl_project_appreciations;
DELETE FROM project.tbl_project_documents;
DELETE FROM project.tbl_project_interviews;
DELETE FROM project.tbl_project_invoices;
DELETE FROM project.tbl_project_services;
DELETE FROM project.tbl_project_team_members;
DELETE FROM project.tbl_resource_allocation_requests;
DELETE FROM project.tbl_project_drafts;
UPDATE project.tbl_projects SET "RenewedFromProjectId" = NULL;
DELETE FROM project.tbl_projects;

-- 4. Customers, sub-ventures, contacts & manager change requests
DELETE FROM customer.tbl_manager_change_requests;
DELETE FROM customer.tbl_client_assignments;
DELETE FROM customer.tbl_client_contacts;
DELETE FROM customer.tbl_sub_ventures;
DELETE FROM customer.tbl_clients;

-- 5. Resources (preserve any employee row linked to an Admin user)
DELETE FROM master.mst_reporting_managers;
DELETE FROM resource.log_employee_activity;
DELETE FROM resource.tbl_exited_employees;

UPDATE resource.tbl_employees
SET "ReportingManagerId" = NULL,
    "ProjectManagerId" = NULL,
    "EngagementManagerEmployeeId" = NULL;

DELETE FROM resource.tbl_employees e
WHERE (e."UserId" IS NULL
   OR e."UserId" NOT IN (
       SELECT u."Id"
       FROM auth.tbl_users u
       JOIN auth.tbl_roles r ON r."Id" = u."RoleId"
       WHERE r."Name" = 'Admin'
   ))
  AND lower(e."WorkEmail") NOT IN (
      SELECT lower(u."Email")
      FROM auth.tbl_users u
      JOIN auth.tbl_roles r ON r."Id" = u."RoleId"
      WHERE r."Name" = 'Admin'
  );

-- 6. Users, sessions & activity logs (keep Admin user accounts only)
DELETE FROM auth.tbl_refresh_tokens;
DELETE FROM auth.log_module_activity;

DELETE FROM auth.tbl_users u
WHERE u."RoleId" NOT IN (
    SELECT r."Id"
    FROM auth.tbl_roles r
    WHERE r."Name" = 'Admin'
);

COMMIT;

