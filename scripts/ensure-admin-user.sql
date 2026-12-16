-- Ensure an active Admin account exists in both auth.tbl_users and resource.tbl_employees.
-- Optional session settings (used by scripts/ensure-admin-user.sh):
--   SET pms.admin_email = 'admin@talakunchi.com';
--   SET pms.admin_code  = 'TK-0004';
--   SET pms.admin_first = 'Admin';
--   SET pms.admin_last  = 'User';
-- Default UAT password hash matches: Uat@12345

BEGIN;

DO $$
DECLARE
    v_email text := COALESCE(NULLIF(trim(current_setting('pms.admin_email', true)), ''), 'admin@talakunchi.com');
    v_emp_code text := COALESCE(NULLIF(trim(current_setting('pms.admin_code', true)), ''), 'TK-0004');
    v_first text := COALESCE(NULLIF(trim(current_setting('pms.admin_first', true)), ''), 'Admin');
    v_last text := COALESCE(NULLIF(trim(current_setting('pms.admin_last', true)), ''), 'User');
    v_pwd_hash text := '$2a$12$TP4r0aD6CpJxywPaf61w/.njTZJZfyICpgZ7aSSKbSiDXlgKkLV6O';
    v_admin_role_id uuid;
    v_user_id uuid;
    v_dept_id uuid;
    v_status_id uuid;
    v_user_code text;
    v_emp_row_code text;
BEGIN
    SELECT "Id" INTO v_admin_role_id
    FROM auth.tbl_roles
    WHERE "Name" = 'Admin' AND "DeletedAtUtc" IS NULL
    LIMIT 1;

    IF v_admin_role_id IS NULL THEN
        RAISE EXCEPTION 'Admin role not found in auth.tbl_roles';
    END IF;

    SELECT "Id" INTO v_dept_id
    FROM master.mst_departments
    WHERE "DeletedAtUtc" IS NULL AND "Name" ILIKE '%Core%'
    LIMIT 1;

    SELECT "Id" INTO v_status_id
    FROM master.mst_employee_statuses
    WHERE "DeletedAtUtc" IS NULL AND "Name" = 'Active'
    LIMIT 1;

    SELECT "Id" INTO v_user_id
    FROM auth.tbl_users
    WHERE lower("Email") = lower(v_email)
    LIMIT 1;

    IF v_user_id IS NULL THEN
        v_user_id := gen_random_uuid();
        v_user_code := v_emp_code;
        IF EXISTS (SELECT 1 FROM auth.tbl_users WHERE lower("EmployeeId") = lower(v_user_code)) THEN
            v_user_code := 'ADM-' || upper(substr(md5(lower(v_email)), 1, 4));
        END IF;

        INSERT INTO auth.tbl_users (
            "Id", "Email", "PasswordHash", "Name", "EmployeeId",
            "IsActive", "MustChangePassword", "RoleId", "CreatedAtUtc",
            "FailedLoginAttempts", "AuthProvider"
        ) VALUES (
            v_user_id,
            v_email,
            v_pwd_hash,
            trim(v_first || ' ' || v_last),
            v_user_code,
            TRUE,
            FALSE,
            v_admin_role_id,
            now(),
            0,
            'Local'
        );
    ELSE
        UPDATE auth.tbl_users
        SET "RoleId" = v_admin_role_id,
            "IsActive" = TRUE,
            "DeletedAtUtc" = NULL,
            "FailedLoginAttempts" = 0,
            "LockedUntilUtc" = NULL,
            "PasswordHash" = v_pwd_hash,
            "MustChangePassword" = FALSE,
            "UpdatedAtUtc" = now()
        WHERE "Id" = v_user_id;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM resource.tbl_employees
        WHERE lower("WorkEmail") = lower(v_email)
    ) THEN
        v_emp_row_code := v_emp_code;
        IF EXISTS (SELECT 1 FROM resource.tbl_employees WHERE lower("EmployeeCode") = lower(v_emp_row_code)) THEN
            v_emp_row_code := 'ADM-' || upper(substr(md5(lower(v_email)), 1, 4));
        END IF;

        INSERT INTO resource.tbl_employees (
            "Id", "EmployeeCode", "FirstName", "LastName", "WorkEmail",
            "DepartmentId", "Role", "Status", "EmployeeStatusId",
            "Skills", "Certifications", "Languages", "UserId", "CreatedAtUtc"
        ) VALUES (
            gen_random_uuid(),
            v_emp_row_code,
            v_first,
            v_last,
            v_email,
            v_dept_id,
            'Admin',
            'Active',
            v_status_id,
            '[]'::jsonb,
            '[]'::jsonb,
            '[]'::jsonb,
            v_user_id,
            now()
        );
    ELSE
        UPDATE resource.tbl_employees
        SET "UserId" = v_user_id,
            "Role" = 'Admin',
            "Status" = 'Active',
            "EmployeeStatusId" = COALESCE("EmployeeStatusId", v_status_id),
            "DeletedAtUtc" = NULL,
            "UpdatedAtUtc" = now()
        WHERE lower("WorkEmail") = lower(v_email);
    END IF;
END $$;

SELECT u."Email", u."EmployeeId", r."Name" AS role_name, u."IsActive",
       e."EmployeeCode", e."WorkEmail", e."UserId"
FROM auth.tbl_users u
JOIN auth.tbl_roles r ON r."Id" = u."RoleId"
LEFT JOIN resource.tbl_employees e ON e."UserId" = u."Id"
WHERE lower(u."Email") = lower(COALESCE(NULLIF(trim(current_setting('pms.admin_email', true)), ''), 'admin@talakunchi.com'));

COMMIT;
