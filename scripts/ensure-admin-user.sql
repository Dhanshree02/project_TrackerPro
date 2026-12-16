-- Ensure an active Admin account exists in both auth.tbl_users and resource.tbl_employees
-- with the exact same EmployeeCode / EmployeeId matching CK_employees_EmployeeCode_Format (TK-XXXX).
-- Optional session settings (used by scripts/ensure-admin-user.sh):
--   SET pms.admin_email = 'admin@talakunchi.com';
--   SET pms.admin_code  = 'TK-0000';
--   SET pms.admin_first = 'Admin';
--   SET pms.admin_last  = 'User';
-- Default UAT password hash matches: Uat@12345

BEGIN;

DO $$
DECLARE
    v_email text := COALESCE(NULLIF(trim(current_setting('pms.admin_email', true)), ''), 'admin@talakunchi.com');
    v_requested_code text := COALESCE(NULLIF(trim(current_setting('pms.admin_code', true)), ''), 'TK-0000');
    v_first text := COALESCE(NULLIF(trim(current_setting('pms.admin_first', true)), ''), 'Admin');
    v_last text := COALESCE(NULLIF(trim(current_setting('pms.admin_last', true)), ''), 'User');
    v_pwd_hash text := '$2a$12$TP4r0aD6CpJxywPaf61w/.njTZJZfyICpgZ7aSSKbSiDXlgKkLV6O';
    v_admin_role_id uuid;
    v_user_id uuid;
    v_emp_id uuid;
    v_dept_id uuid;
    v_status_id uuid;
    v_code text;
    v_candidate text;
    i integer;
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

    SELECT "Id" INTO v_emp_id
    FROM resource.tbl_employees
    WHERE lower("WorkEmail") = lower(v_email)
    LIMIT 1;

    -- Pick a TK-XXXX code valid under CK_employees_EmployeeCode_Format and unused by any OTHER user or employee.
    IF v_requested_code ~ '^(TK|TKI)-[0-9]{4}$'
       AND NOT EXISTS (
           SELECT 1 FROM auth.tbl_users
           WHERE lower("EmployeeId") = lower(v_requested_code)
             AND (v_user_id IS NULL OR "Id" <> v_user_id)
       )
       AND NOT EXISTS (
           SELECT 1 FROM resource.tbl_employees
           WHERE lower("EmployeeCode") = lower(v_requested_code)
             AND (v_emp_id IS NULL OR "Id" <> v_emp_id)
       ) THEN
        v_code := upper(v_requested_code);
    ELSE
        -- Try TK-0000 first, then TK-9001..TK-9999 so we never collide with TK-0001..TK-0009
        IF NOT EXISTS (
               SELECT 1 FROM auth.tbl_users
               WHERE lower("EmployeeId") = 'tk-0000'
                 AND (v_user_id IS NULL OR "Id" <> v_user_id)
           )
           AND NOT EXISTS (
               SELECT 1 FROM resource.tbl_employees
               WHERE lower("EmployeeCode") = 'tk-0000'
                 AND (v_emp_id IS NULL OR "Id" <> v_emp_id)
           ) THEN
            v_code := 'TK-0000';
        ELSE
            FOR i IN 9001..9999 LOOP
                v_candidate := 'TK-' || lpad(i::text, 4, '0');
                IF NOT EXISTS (
                       SELECT 1 FROM auth.tbl_users
                       WHERE lower("EmployeeId") = lower(v_candidate)
                         AND (v_user_id IS NULL OR "Id" <> v_user_id)
                   )
                   AND NOT EXISTS (
                       SELECT 1 FROM resource.tbl_employees
                       WHERE lower("EmployeeCode") = lower(v_candidate)
                         AND (v_emp_id IS NULL OR "Id" <> v_emp_id)
                   ) THEN
                    v_code := v_candidate;
                    EXIT;
                END IF;
            END LOOP;
        END IF;
    END IF;

    IF v_code IS NULL THEN
        RAISE EXCEPTION 'Could not find a free TK-XXXX EmployeeCode for Admin';
    END IF;

    IF v_user_id IS NULL THEN
        v_user_id := gen_random_uuid();
        INSERT INTO auth.tbl_users (
            "Id", "Email", "PasswordHash", "Name", "EmployeeId",
            "IsActive", "MustChangePassword", "RoleId", "CreatedAtUtc",
            "FailedLoginAttempts", "AuthProvider"
        ) VALUES (
            v_user_id,
            v_email,
            v_pwd_hash,
            trim(v_first || ' ' || v_last),
            v_code,
            TRUE,
            FALSE,
            v_admin_role_id,
            now(),
            0,
            'Local'
        );
    ELSE
        UPDATE auth.tbl_users
        SET "EmployeeId" = v_code,
            "RoleId" = v_admin_role_id,
            "IsActive" = TRUE,
            "DeletedAtUtc" = NULL,
            "FailedLoginAttempts" = 0,
            "LockedUntilUtc" = NULL,
            "PasswordHash" = v_pwd_hash,
            "MustChangePassword" = FALSE,
            "UpdatedAtUtc" = now()
        WHERE "Id" = v_user_id;
    END IF;

    IF v_emp_id IS NULL THEN
        INSERT INTO resource.tbl_employees (
            "Id", "EmployeeCode", "FirstName", "LastName", "WorkEmail",
            "DepartmentId", "Role", "Status", "EmployeeStatusId",
            "Skills", "Certifications", "Languages", "UserId", "CreatedAtUtc"
        ) VALUES (
            gen_random_uuid(),
            v_code,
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
        SET "EmployeeCode" = v_code,
            "UserId" = v_user_id,
            "Role" = 'Admin',
            "Status" = 'Active',
            "EmployeeStatusId" = COALESCE("EmployeeStatusId", v_status_id),
            "DeletedAtUtc" = NULL,
            "UpdatedAtUtc" = now()
        WHERE "Id" = v_emp_id;
    END IF;
END $$;

SELECT u."Email", u."EmployeeId", r."Name" AS role_name, u."IsActive",
       e."EmployeeCode", e."WorkEmail", e."UserId"
FROM auth.tbl_users u
JOIN auth.tbl_roles r ON r."Id" = u."RoleId"
LEFT JOIN resource.tbl_employees e ON e."UserId" = u."Id"
WHERE lower(u."Email") = lower(COALESCE(NULLIF(trim(current_setting('pms.admin_email', true)), ''), 'admin@talakunchi.com'));

COMMIT;
