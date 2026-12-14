using System.Diagnostics;
using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Infrastructure.Persistence.Seeding;
using PMS.API.Modules.Resources.DTOs;
using PMS.API.Modules.Resources.Models;
using PMS.API.Modules.Resources.Validators;
using PMS.API.Shared.BulkImport;
using PMS.API.Shared.Exceptions;
using PMS.API.Shared.Validation;

namespace PMS.API.Modules.Resources.Services;

internal static class EmployeeBulkWorkbook
{
    public const int MaxRows = 500;
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>
    /// Exact 35 fields present in Sections 1–4 of the Employee Onboarding Form.
    /// Excludes PMO section (Section 5) and non-onboarding profile fields.
    /// </summary>
    public static readonly string[] Headers =
    [
        "TK ID",                           // 1
        "First Name",                      // 2
        "Last Name",                       // 3
        "Work Email",                      // 4
        "Phone (Personal)",                // 5
        "Alternate Contact Number",        // 6
        "Current address - Railway Station", // 7  (Dropdown: Mumbai Stations)
        "Emergency Contact Name",          // 8
        "Emergency Contact Number",        // 9
        "Relation with Emergency Contact", // 10 (Dropdown: Emergency Relations)
        "Department",                      // 11 (Dropdown: Live db.Departments)
        "Designation",                     // 12 (Dropdown: Live db.Designations)
        "Sub-Department",                  // 13 (Dropdown: sub-departments of the row's department and designation)
        "Business Unit",                   // 14 (Dropdown: Live db.BusinessUnits)
        "Reporting Manager Code",          // 15 (Dropdown: Live manager codes)
        "Work Location",                   // 16 (Dropdown: Live db.WorkLocations)
        "Location (Onsite)",               // 17
        "Date of Joining",                 // 18
        "Asset ID",                        // 19
        "Employee Status",                 // 20 (Dropdown: Live db.EmployeeStatuses)
        "Worker Type",                     // 21 (Dropdown: Worker Types)
        "Bond Delivered",                  // 22 (Dropdown: Yes / No)
        "Bond Duration (Months)",          // 23 (Dropdown: 0, 12, 24, 36)
        "Bond Expiry Date",                // 24
        "Bond Status",                     // 25 (Dropdown: Active, Completed, No Bond)
        "Graduation Degree Name",          // 26 (Dropdown: Live db.GraduationDegrees)
        "Graduation - Passing Year",       // 27 (Dropdown: Passing Years)
        "Post Graduation Degree Name",     // 28 (Dropdown: Live db.PostGraduationDegrees + NA)
        "Post Graduation - Passing Year",  // 29 (Dropdown: NA + Passing Years)
        "Exp / Fresher",                   // 30 (Dropdown: Fresher / Experienced)
        "Prior Total Exp (Years)",         // 31
        "Prior Total Exp (Months)",        // 32 (Dropdown: 0..11)
        "Prior Relevant Exp (Years)",      // 33
        "Prior Relevant Exp (Months)",     // 34 (Dropdown: 0..11)
        "Certification Details",           // 35
        "Login Access",                    // 36 (Dropdown: Employee and login / Employee only)
    ];

    /// <summary>
    /// Mandatory fields that must be provided during bulk employee upload.
    /// In the generated sample Excel file, these headers are highlighted in RED with an asterisk (*).
    /// </summary>
    public static readonly HashSet<string> MandatoryHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "TK ID",
        "First Name",
        "Last Name",
        "Work Email",
        "Phone (Personal)",
        "Current address - Railway Station",
        "Emergency Contact Name",
        "Emergency Contact Number",
        "Relation with Emergency Contact",
        "Department",
        "Designation",
        "Reporting Manager Code",
        "Work Location",
        "Date of Joining",
        "Employee Status",
        "Worker Type",
        "Bond Delivered",
        "Exp / Fresher",
        "Login Access",
    };

    internal static readonly string[] MumbaiStations =
    [
        // Western Line
        "Churchgate (Western Line)",
        "Marine Lines (Western Line)",
        "Charni Road (Western Line)",
        "Grant Road (Western Line)",
        "Mumbai Central (Western Line)",
        "Mahalaxmi (Western Line)",
        "Lower Parel (Western Line)",
        "Prabhadevi (Western Line)",
        "Dadar (Western Line)",
        "Matunga Road (Western Line)",
        "Mahim (Western Line)",
        "Bandra (Western Line)",
        "Khar Road (Western Line)",
        "Santacruz (Western Line)",
        "Vile Parle (Western Line)",
        "Andheri (Western Line)",
        "Jogeshwari (Western Line)",
        "Ram Mandir (Western Line)",
        "Goregaon (Western Line)",
        "Malad (Western Line)",
        "Kandivali (Western Line)",
        "Borivali (Western Line)",
        "Dahisar (Western Line)",
        "Mira Road (Western Line)",
        "Bhayandar (Western Line)",
        "Naigaon (Western Line)",
        "Vasai Road (Western Line)",
        "Nallasopara (Western Line)",
        "Virar (Western Line)",
        "Vaitarna (Western Line)",
        "Saphale (Western Line)",
        "Kelve Road (Western Line)",
        "Palghar (Western Line)",
        "Umroli (Western Line)",
        "Boisar (Western Line)",
        "Vangaon (Western Line)",
        "Dahanu Road (Western Line)",
        // Central Line
        "CSMT (Central Line)",
        "Masjid (Central Line)",
        "Sandhurst Road (Central Line)",
        "Byculla (Central Line)",
        "Chinchpokli (Central Line)",
        "Currey Road (Central Line)",
        "Parel (Central Line)",
        "Dadar (Central Line)",
        "Matunga (Central Line)",
        "Sion (Central Line)",
        "Kurla (Central Line)",
        "Vidyavihar (Central Line)",
        "Ghatkopar (Central Line)",
        "Vikhroli (Central Line)",
        "Kanjurmarg (Central Line)",
        "Bhandup (Central Line)",
        "Nahur (Central Line)",
        "Mulund (Central Line)",
        "Thane (Central Line)",
        "Kalwa (Central Line)",
        "Mumbra (Central Line)",
        "Diva (Central Line)",
        "Kopar (Central Line)",
        "Dombivli (Central Line)",
        "Thakurli (Central Line)",
        "Kalyan (Central Line)",
        "Shahad (Central Line)",
        "Ambivli (Central Line)",
        "Titwala (Central Line)",
        "Khadavli (Central Line)",
        "Vasind (Central Line)",
        "Asangaon (Central Line)",
        "Atgaon (Central Line)",
        "Thansit (Central Line)",
        "Khardi (Central Line)",
        "Umbermali (Central Line)",
        "Kasara (Central Line)",
        "Vithalwadi (Central Line)",
        "Ulhasnagar (Central Line)",
        "Ambernath (Central Line)",
        "Badlapur (Central Line)",
        "Vangani (Central Line)",
        "Shelu (Central Line)",
        "Neral (Central Line)",
        "Bhivpuri Road (Central Line)",
        "Karjat (Central Line)",
        "Palasdari (Central Line)",
        "Kelavli (Central Line)",
        "Dolavli (Central Line)",
        "Lowjee (Central Line)",
        "Khopoli (Central Line)",
        // Harbour Line
        "CSMT (Harbour Line)",
        "Masjid (Harbour Line)",
        "Sandhurst Road (Harbour Line)",
        "Dockyard Road (Harbour Line)",
        "Reay Road (Harbour Line)",
        "Cotton Green (Harbour Line)",
        "Sewri (Harbour Line)",
        "Vadala Road (Harbour Line)",
        "Kings Circle (Harbour Line)",
        "GTB Nagar (Harbour Line)",
        "Chunabhatti (Harbour Line)",
        "Kurla (Harbour Line)",
        "Tilak Nagar (Harbour Line)",
        "Chembur (Harbour Line)",
        "Govandi (Harbour Line)",
        "Mankhurd (Harbour Line)",
        "Vashi (Harbour Line)",
        "Sanpada (Harbour Line)",
        "Juinagar (Harbour Line)",
        "Nerul (Harbour Line)",
        "Seawoods-Darave (Harbour Line)",
        "CBD Belapur (Harbour Line)",
        "Kharghar (Harbour Line)",
        "Mansarovar (Harbour Line)",
        "Khandeshwar (Harbour Line)",
        "Panvel (Harbour Line)",
        // Trans-Harbour Line
        "Thane (Trans-Harbour Line)",
        "Digha Gaon (Trans-Harbour Line)",
        "Airoli (Trans-Harbour Line)",
        "Rabale (Trans-Harbour Line)",
        "Ghansoli (Trans-Harbour Line)",
        "Kopar Khairane (Trans-Harbour Line)",
        "Turbhe (Trans-Harbour Line)",
        "Sanpada (Trans-Harbour Line)",
        "Vashi (Trans-Harbour Line)",
        "Juinagar (Trans-Harbour Line)",
        "Nerul (Trans-Harbour Line)",
        "Seawoods-Darave (Trans-Harbour Line)",
        "CBD Belapur (Trans-Harbour Line)",
        "Panvel (Trans-Harbour Line)",
    ];

    public static async Task<byte[]> BuildSampleAsync(AppDbContext db, CancellationToken ct = default)
    {
        // 1. Fetch live master options from database
        var departments = await db.Departments
            .Where(d => d.DeletedAtUtc == null && d.IsActive)
            .OrderBy(d => d.Name)
            .Select(d => d.Name)
            .ToListAsync(ct);
        if (departments.Count == 0)
            departments = ["Services - Testing", "Services - Consulting", "R&D", "PMO", "Core"];

        var rawDesignationPairs = await (
            from designation in db.Designations
            where designation.DeletedAtUtc == null && designation.IsActive && designation.DepartmentId != null
            join department in db.Departments.Where(d => d.DeletedAtUtc == null && d.IsActive)
                on designation.DepartmentId equals department.Id
            select new
            {
                DepartmentId = department.Id,
                Department = department.Name,
                DesignationId = designation.Id,
                Name = designation.Name,
                SubDepartment = designation.SubDepartment,
            }).ToListAsync(ct);
        var designationPairs = rawDesignationPairs
            .Where(row => !IsCoreIntern(row.Department, row.Name))
            .ToList();
        var orderedDesignations = designationPairs
            .OrderBy(row => row.Department, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .Select(row => (row.Department, row.Name, row.SubDepartment))
            .ToList();
        if (orderedDesignations.Count == 0)
        {
            orderedDesignations =
            [
                ("Services - Testing", "PenTester - I", "Service - Testing - AppSec"),
                ("Services - Testing", "Senior Pentester - I", "Service - Testing - AppSec"),
                ("Services - Consulting", "GRC Auditor - I", "Services - Consulting"),
                ("Functional - Project Management", "Associate PMO - I", "PMO (Project Management Office)"),
            ];
        }

        var workLocations = await db.WorkLocations
            .Where(w => w.DeletedAtUtc == null && w.IsActive)
            .OrderBy(w => w.SortOrder).ThenBy(w => w.Name)
            .Select(w => w.Name)
            .ToListAsync(ct);
        if (workLocations.Count == 0)
            workLocations = ["Suvidha Square, Andheri", "Navare Plaza, Dombivli", "Onsite"];

        var businessUnits = await db.BusinessUnits
            .Where(b => b.DeletedAtUtc == null && b.IsActive)
            .OrderBy(b => b.Name)
            .Select(b => b.Name)
            .ToListAsync(ct);
        if (businessUnits.Count == 0)
            businessUnits = ["Talakunchi Networks Private Limited"];

        var employeeStatuses = await db.EmployeeStatuses
            .Where(s => s.DeletedAtUtc == null && s.IsActive)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
            .Select(s => s.Name)
            .ToListAsync(ct);
        if (employeeStatuses.Count == 0)
            employeeStatuses = ["Active", "Active - Probation", "Terminated", "Absconded", "Resigned", "Resignation Under Review"];

        var gradDegrees = await db.GraduationDegrees
            .Where(g => g.DeletedAtUtc == null && g.IsActive)
            .OrderBy(g => g.Name)
            .Select(g => g.Name)
            .ToListAsync(ct);
        if (gradDegrees.Count == 0)
            gradDegrees = ["BE", "B.Tech", "B.Sc", "BCA", "B.Com", "BBA", "BA"];

        var postGradDegrees = await db.PostGraduationDegrees
            .Where(p => p.DeletedAtUtc == null && p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => p.Name)
            .ToListAsync(ct);
        if (!postGradDegrees.Contains("NA", StringComparer.OrdinalIgnoreCase))
            postGradDegrees.Insert(0, "NA");
        if (postGradDegrees.Count == 1)
            postGradDegrees = ["NA", "M.Tech", "ME", "M.Sc", "MCA", "M.Com", "MBA"];

        var managerRows = await db.Employees
            .Where(e => e.DeletedAtUtc == null
                && !string.IsNullOrEmpty(e.EmployeeCode)
                && e.Status != "Resigned"
                && e.Status != "Terminated"
                && e.Status != "Absconded"
                && (e.Designation == null || e.Designation.Name.ToLower() != "intern"))
            .OrderBy(e => e.EmployeeCode)
            .Select(e => new
            {
                e.EmployeeCode,
                Label = string.IsNullOrEmpty(e.FirstName)
                    ? e.EmployeeCode
                    : (e.EmployeeCode + " - " + e.FirstName + " " + e.LastName).Trim(),
            })
            .ToListAsync(ct);
        var managerCodes = managerRows.Select(m => m.Label).ToList();
        var managerLabelByCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in managerRows)
            managerLabelByCode.TryAdd(row.EmployeeCode, row.Label);
        if (managerCodes.Count == 0)
            managerCodes = ["TK-0001 - Default Manager"];

        // Fixed categorical options matching onboarding form
        string[] emergencyRelations = ["Father", "Mother", "Spouse", "Sibling", "Guardian", "Friend", "Other"];
        string[] workerTypes = ["Permanent", "Intern", "Contract"];
        string[] bondDeliveredOptions = ["Yes", "No"];
        string[] bondDurationOptions = ["0", "12", "24", "36"];
        string[] bondStatusOptions = ["Active", "Completed", "No Bond"];
        string[] expTypes = ["Fresher", "Experienced"];
        string[] expMonthOptions = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11"];

        var currentYear = DateTime.UtcNow.Year;
        var gradYears = Enumerable.Range(0, 55).Select(i => (currentYear - i).ToString(CultureInfo.InvariantCulture)).ToArray();
        var postGradYears = new[] { "NA" }.Concat(gradYears).ToArray();

        using var workbook = new XLWorkbook();

        // ── Sheet 1: Employees ──
        var sheet = workbook.Worksheets.Add("Employees");
        sheet.Row(1).Height = 28;
        sheet.Row(1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        for (var i = 0; i < Headers.Length; i++)
        {
            var header = Headers[i];
            var isMandatory = MandatoryHeaders.Contains(header);
            var cell = sheet.Cell(1, i + 1);
            cell.Value = isMandatory ? $"{header} *" : header;
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontSize = 11;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

            if (isMandatory)
            {
                // Distinct red highlight for mandatory fields
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#FEE2E2"); // Soft red fill
                cell.Style.Font.FontColor = XLColor.FromHtml("#991B1B"); // Deep crimson red text
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#EF4444"); // Red border
            }
            else
            {
                // Soft slate styling for optional fields
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9"); // Soft slate fill
                cell.Style.Font.FontColor = XLColor.FromHtml("#334155"); // Slate dark text
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
            }
        }

        var sampleOrg = (
            Department: orderedDesignations[0].Department,
            Designation: orderedDesignations[0].Name,
            SubDepartment: SplitSubDepartments(orderedDesignations[0].SubDepartment).FirstOrDefault() ?? "",
            ReportingManager: string.Equals(orderedDesignations[0].Department.Trim(), "Core", StringComparison.OrdinalIgnoreCase)
                ? ""
                : managerCodes.FirstOrDefault() ?? "TK-0001 - Default Manager");

        var mgrEligibilityByKey = new List<(string Key, ReportingManagerEligibilityDto Eligibility)>();

        if (designationPairs.Count > 0)
        {
            var hierarchyCtx = await ReportingHierarchyResolver.BuildBulkContextAsync(db, ct);
            (string Department, string Designation, string SubDepartment, string ReportingManager)? firstNonCoreWithManager = null;
            (string Department, string Designation, string SubDepartment, string ReportingManager)? firstNoManagerRequired = null;

            foreach (var pair in designationPairs
                .OrderBy(r => r.Department, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            {
                var subs = SplitSubDepartments(pair.SubDepartment);
                if (subs.Count == 0)
                {
                    var eligibility = ReportingHierarchyResolver.EvaluateEligibility(
                        hierarchyCtx, pair.DepartmentId, pair.DesignationId, null, null, null);
                    mgrEligibilityByKey.Add(($"{pair.Department}||{pair.Name}||", eligibility));

                    if (eligibility.RequiresReportingManager && eligibility.Managers.Count > 0 && firstNonCoreWithManager is null)
                    {
                        var code = eligibility.Managers[0].Code;
                        var label = managerLabelByCode.TryGetValue(code, out var full) ? full : code;
                        firstNonCoreWithManager = (pair.Department, pair.Name, "", label);
                    }
                    else if (!eligibility.RequiresReportingManager && firstNoManagerRequired is null)
                    {
                        firstNoManagerRequired = (pair.Department, pair.Name, "", "");
                    }
                }
                else
                {
                    for (var sIdx = 0; sIdx < subs.Count; sIdx++)
                    {
                        var sub = subs[sIdx];
                        var eligibility = ReportingHierarchyResolver.EvaluateEligibility(
                            hierarchyCtx, pair.DepartmentId, pair.DesignationId, sub, null, null);
                        mgrEligibilityByKey.Add(($"{pair.Department}||{pair.Name}||{sub}", eligibility));
                        if (sIdx == 0)
                        {
                            // Fallback key when user leaves optional Sub-Department blank
                            mgrEligibilityByKey.Add(($"{pair.Department}||{pair.Name}||", eligibility));

                            if (eligibility.RequiresReportingManager && eligibility.Managers.Count > 0 && firstNonCoreWithManager is null)
                            {
                                var code = eligibility.Managers[0].Code;
                                var label = managerLabelByCode.TryGetValue(code, out var full) ? full : code;
                                firstNonCoreWithManager = (pair.Department, pair.Name, sub, label);
                            }
                            else if (!eligibility.RequiresReportingManager && firstNoManagerRequired is null)
                            {
                                firstNoManagerRequired = (pair.Department, pair.Name, sub, "");
                            }
                        }
                    }
                }
            }

            if (firstNonCoreWithManager is not null)
            {
                sampleOrg = firstNonCoreWithManager.Value;
                if (!string.IsNullOrEmpty(sampleOrg.ReportingManager)
                    && !managerCodes.Contains(sampleOrg.ReportingManager, StringComparer.OrdinalIgnoreCase))
                {
                    managerCodes.Insert(0, sampleOrg.ReportingManager);
                }
            }
            else if (firstNoManagerRequired is not null)
            {
                sampleOrg = firstNoManagerRequired.Value;
            }
        }

        // Example data row matching all 35 onboarding fields
        var example = new[]
        {
            "TK-9999",                                                // 1. TK ID
            "Sample",                                                 // 2. First Name
            "Employee",                                               // 3. Last Name
            "sample.employee@talakunchi.com",                         // 4. Work Email
            "9820099999",                                             // 5. Phone (Personal)
            "9820099998",                                             // 6. Alternate Contact Number
            "Andheri (Western Line)",                                 // 7. Current address - Railway Station
            "Sanjay Employee",                                        // 8. Emergency Contact Name
            "9811099999",                                             // 9. Emergency Contact Number
            "Father",                                                 // 10. Relation with Emergency Contact
            sampleOrg.Department,                                     // 11. Department
            sampleOrg.Designation,                                    // 12. Designation
            sampleOrg.SubDepartment,                                  // 13. Sub-Department
            businessUnits.FirstOrDefault() ?? "Talakunchi Networks Private Limited", // 14. Business Unit
            sampleOrg.ReportingManager,                               // 15. Reporting Manager Code
            workLocations.FirstOrDefault() ?? "Suvidha Square, Andheri",             // 16. Work Location
            "",                                                       // 17. Location (Onsite)
            DateTime.UtcNow.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),    // 18. Date of Joining
            "AST-1001",                                               // 19. Asset ID
            employeeStatuses.FirstOrDefault() ?? "Active",            // 20. Employee Status
            "Permanent",                                              // 21. Worker Type
            "Yes",                                                    // 22. Bond Delivered
            "24",                                                     // 23. Bond Duration (Months)
            DateTime.UtcNow.AddYears(2).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), // 24. Bond Expiry Date
            "Active",                                                 // 25. Bond Status
            gradDegrees.FirstOrDefault() ?? "BE",                     // 26. Graduation Degree Name
            "2022",                                                   // 27. Graduation - Passing Year
            "NA",                                                     // 28. Post Graduation Degree Name
            "NA",                                                     // 29. Post Graduation - Passing Year
            "Experienced",                                            // 30. Exp / Fresher
            "2",                                                      // 31. Prior Total Exp (Years)
            "6",                                                      // 32. Prior Total Exp (Months)
            "2",                                                      // 33. Prior Relevant Exp (Years)
            "0",                                                      // 34. Prior Relevant Exp (Months)
            "ISO 27001, CEH",                                         // 35. Certification Details
            "Employee only",                                          // 36. Login Access
        };

        sheet.Row(2).Height = 22;
        sheet.Row(2).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Range(2, 18, MaxRows, 18).Style.DateFormat.Format = "dd-MM-yyyy";
        sheet.Range(2, 24, MaxRows, 24).Style.DateFormat.Format = "dd-MM-yyyy";
        for (var i = 0; i < example.Length; i++)
        {
            var cell = sheet.Cell(2, i + 1);
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            if ((i == 17 || i == 23)
                && DateOnly.TryParseExact(example[i], "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sampleDate))
            {
                cell.Value = sampleDate.ToDateTime(TimeOnly.MinValue);
                cell.Style.DateFormat.Format = "dd-MM-yyyy";
                continue;
            }

            cell.Value = example[i];
        }

        // ── Sheet 2: Lookups ──
        var lookups = workbook.Worksheets.Add("Lookups");

        int WriteLookupColumn(int col, string header, IReadOnlyList<string> items)
        {
            lookups.Cell(1, col).Value = header;
            lookups.Cell(1, col).Style.Font.Bold = true;
            for (var r = 0; r < items.Count; r++)
                lookups.Cell(r + 2, col).Value = items[r];
            return items.Count;
        }

        var stations = await db.AddressCities
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name)
            .Select(c => c.Name)
            .ToListAsync(ct);
        if (stations.Count == 0)
            stations = AddressCityCatalog.Names.ToList();

        var lCol = 1;
        var countStations = WriteLookupColumn(lCol++, "CurrentAddressCity", stations);
        var countRelations = WriteLookupColumn(lCol++, "EmergencyRelation", emergencyRelations);

        // Department, Designation, and Sub-Department share a row so each
        // sub-department is listed under the designation it belongs to.
        var mappedOrgRows = new List<(string Department, string Designation, string SubDepartment)>();
        foreach (var row in orderedDesignations)
        {
            var subs = SplitSubDepartments(row.SubDepartment);
            if (subs.Count == 0)
                mappedOrgRows.Add((row.Department, row.Name, ""));
            else
            {
                foreach (var sub in subs)
                    mappedOrgRows.Add((row.Department, row.Name, sub));
            }
        }

        var departmentCol = lCol++;
        var designationCol = lCol++;
        var subDepartmentCol = lCol++;
        lookups.Cell(1, departmentCol).Value = "Department";
        lookups.Cell(1, departmentCol).Style.Font.Bold = true;
        lookups.Cell(1, designationCol).Value = "Designation";
        lookups.Cell(1, designationCol).Style.Font.Bold = true;
        lookups.Cell(1, subDepartmentCol).Value = "SubDepartment";
        lookups.Cell(1, subDepartmentCol).Style.Font.Bold = true;
        for (var r = 0; r < mappedOrgRows.Count; r++)
        {
            lookups.Cell(r + 2, departmentCol).Value = mappedOrgRows[r].Department;
            lookups.Cell(r + 2, designationCol).Value = mappedOrgRows[r].Designation;
            lookups.Cell(r + 2, subDepartmentCol).Value = mappedOrgRows[r].SubDepartment;
        }

        var countBusinessUnits = WriteLookupColumn(lCol++, "BusinessUnit", businessUnits);
        var countManagers = WriteLookupColumn(lCol++, "ReportingManagerCode", managerCodes);
        var countWorkLocations = WriteLookupColumn(lCol++, "WorkLocation", workLocations);
        var countStatuses = WriteLookupColumn(lCol++, "EmployeeStatus", employeeStatuses);
        var countWorkerTypes = WriteLookupColumn(lCol++, "WorkerType", workerTypes);
        var countBondDelivered = WriteLookupColumn(lCol++, "BondDelivered", bondDeliveredOptions);
        var countBondDurations = WriteLookupColumn(lCol++, "BondDurationMonths", bondDurationOptions);
        var countBondStatuses = WriteLookupColumn(lCol++, "BondStatus", bondStatusOptions);
        var countGradDegrees = WriteLookupColumn(lCol++, "GraduationDegree", gradDegrees);
        var countGradYears = WriteLookupColumn(lCol++, "GraduationPassingYear", gradYears);
        var countPostGradDegrees = WriteLookupColumn(lCol++, "PostGraduationDegree", postGradDegrees);
        var countPostGradYears = WriteLookupColumn(lCol++, "PostGraduationPassingYear", postGradYears);
        var countExpTypes = WriteLookupColumn(lCol++, "ExpFresher", expTypes);
        var countExpMonths = WriteLookupColumn(lCol++, "ExpMonths", expMonthOptions);
        var loginAccessCol = lCol;
        var countLoginAccess = WriteLookupColumn(lCol++, "LoginAccess", ["Employee and login", "Employee only"]);

        // Unique department names for the Employees dropdown. The visible Department
        // column repeats a name once per designation, so this list stays separate.
        var departmentListCol = lCol;
        var countDepartments = WriteLookupColumn(departmentListCol, "DepartmentList", departments);
        lookups.Column(departmentListCol).Hide();

        // One hidden list of designations per department, plus a name map so the
        // Employees sheet can show only that department's designations.
        var usedRangeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var departmentRanges = orderedDesignations
            .GroupBy(row => row.Department, StringComparer.OrdinalIgnoreCase)
            .Select(group => (
                Department: group.First().Department,
                Names: group.Select(row => row.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(group => group.Names.Count > 0)
            .ToList();

        var hiddenCol = departmentListCol + 1;
        var rangeByDepartment = new List<(string Department, string RangeName)>();
        foreach (var group in departmentRanges)
        {
            var rangeName = DesignationRangeName(group.Department, usedRangeNames);
            for (var r = 0; r < group.Names.Count; r++)
                lookups.Cell(r + 2, hiddenCol).Value = group.Names[r];
            workbook.DefinedNames.Add(
                rangeName,
                lookups.Range(2, hiddenCol, group.Names.Count + 1, hiddenCol));
            lookups.Column(hiddenCol).Hide();
            rangeByDepartment.Add((group.Department, rangeName));
            hiddenCol++;
        }

        var mapNameCol = hiddenCol;
        var mapRangeCol = hiddenCol + 1;
        lookups.Cell(1, mapNameCol).Value = "DepartmentName";
        lookups.Cell(1, mapRangeCol).Value = "DesignationRange";
        lookups.Cell(1, mapNameCol).Style.Font.Bold = true;
        lookups.Cell(1, mapRangeCol).Style.Font.Bold = true;
        for (var i = 0; i < rangeByDepartment.Count; i++)
        {
            lookups.Cell(i + 2, mapNameCol).Value = rangeByDepartment[i].Department;
            lookups.Cell(i + 2, mapRangeCol).Value = rangeByDepartment[i].RangeName;
        }
        lookups.Column(mapNameCol).Hide();
        lookups.Column(mapRangeCol).Hide();

        // One hidden list of sub-departments per department + designation, so the
        // Employees sheet can show only the sub-departments mapped to that pair.
        var subGroups = mappedOrgRows
            .Where(row => row.SubDepartment.Length > 0)
            .GroupBy(row => $"{row.Department}||{row.Designation}", StringComparer.OrdinalIgnoreCase)
            .Select(group => (
                Key: $"{group.First().Department}||{group.First().Designation}",
                Names: group.Select(row => row.SubDepartment).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(group => group.Names.Count > 0)
            .ToList();

        var subHiddenCol = mapRangeCol + 1;
        var subRangeByKey = new List<(string Key, string RangeName)>();
        foreach (var group in subGroups)
        {
            var rangeName = ExcelListName("Sub_", group.Key, usedRangeNames);
            for (var r = 0; r < group.Names.Count; r++)
                lookups.Cell(r + 2, subHiddenCol).Value = group.Names[r];
            workbook.DefinedNames.Add(
                rangeName,
                lookups.Range(2, subHiddenCol, group.Names.Count + 1, subHiddenCol));
            lookups.Column(subHiddenCol).Hide();
            subRangeByKey.Add((group.Key, rangeName));
            subHiddenCol++;
        }

        var subMapKeyCol = subHiddenCol;
        var subMapRangeCol = subHiddenCol + 1;
        lookups.Cell(1, subMapKeyCol).Value = "DepartmentDesignation";
        lookups.Cell(1, subMapRangeCol).Value = "SubDepartmentRange";
        lookups.Cell(1, subMapKeyCol).Style.Font.Bold = true;
        lookups.Cell(1, subMapRangeCol).Style.Font.Bold = true;
        for (var i = 0; i < subRangeByKey.Count; i++)
        {
            lookups.Cell(i + 2, subMapKeyCol).Value = subRangeByKey[i].Key;
            lookups.Cell(i + 2, subMapRangeCol).Value = subRangeByKey[i].RangeName;
        }
        lookups.Column(subMapKeyCol).Hide();
        lookups.Column(subMapRangeCol).Hide();

        lookups.Columns().AdjustToContents();

        // ── Apply Data Validations with Stop Style (Must pick from dropdown only) ──
        void SetListValidation(int targetCol, int lookupCol, int count, string fieldName)
        {
            if (count <= 0) return;
            var colLetter = lookups.Column(lookupCol).ColumnLetter();
            var range = sheet.Range(2, targetCol, MaxRows, targetCol);
            var validation = range.CreateDataValidation();
            validation.List($"=Lookups!${colLetter}$2:${colLetter}${count + 1}", true);
            validation.ErrorStyle = XLErrorStyle.Stop;
            validation.ErrorTitle = $"Invalid {fieldName}";
            validation.ErrorMessage = $"Please select a valid {fieldName} from the dropdown list.";
            validation.ShowErrorMessage = true;
            validation.ShowInputMessage = true;
            validation.InputTitle = fieldName;
            validation.InputMessage = $"Choose {fieldName} from the list.";
        }

        // 1. Personal Information dropdowns
        SetListValidation(7, 1, countStations, "Current address - Railway Station");
        SetListValidation(10, 2, countRelations, "Relation with Emergency Contact");

        // 2. Organization Assignment dropdowns
        SetListValidation(11, departmentListCol, countDepartments, "Department");
        if (rangeByDepartment.Count > 0)
        {
            var designationHelperCol = Headers.Length + 2;
            var mapNameLetter = lookups.Column(mapNameCol).ColumnLetter();
            var mapRangeLetter = lookups.Column(mapRangeCol).ColumnLetter();
            var mapLastRow = rangeByDepartment.Count + 1;
            for (var row = 2; row <= MaxRows; row++)
            {
                sheet.Cell(row, designationHelperCol).FormulaA1 =
                    $"IF(K{row}=\"\",\"\",IFERROR(VLOOKUP(K{row},Lookups!${mapNameLetter}$2:${mapRangeLetter}${mapLastRow},2,FALSE),\"\"))";
            }

            var helperLetter = sheet.Column(designationHelperCol).ColumnLetter();
            var designationCells = sheet.Range(2, 12, MaxRows, 12);
            var designationValidation = designationCells.CreateDataValidation();
            designationValidation.List($"=INDIRECT({helperLetter}2)", true);
            designationValidation.ErrorStyle = XLErrorStyle.Stop;
            designationValidation.ErrorTitle = "Invalid Designation";
            designationValidation.ErrorMessage = "Select a department first. Designation only lists titles under that department.";
            designationValidation.ShowErrorMessage = true;
            designationValidation.ShowInputMessage = true;
            designationValidation.InputTitle = "Designation";
            designationValidation.InputMessage = "Choose the department in this row first. The list then shows only that department's designations.";
        }
        if (subRangeByKey.Count > 0)
        {
            var subDepartmentHelperCol = Headers.Length + 3;
            var subMapKeyLetter = lookups.Column(subMapKeyCol).ColumnLetter();
            var subMapRangeLetter = lookups.Column(subMapRangeCol).ColumnLetter();
            var subMapLastRow = subRangeByKey.Count + 1;
            for (var row = 2; row <= MaxRows; row++)
            {
                sheet.Cell(row, subDepartmentHelperCol).FormulaA1 =
                    $"IF(OR(K{row}=\"\",L{row}=\"\"),\"\",IFERROR(VLOOKUP(K{row}&\"||\"&L{row},Lookups!${subMapKeyLetter}$2:${subMapRangeLetter}${subMapLastRow},2,FALSE),\"\"))";
            }

            var subHelperLetter = sheet.Column(subDepartmentHelperCol).ColumnLetter();
            var subDepartmentCells = sheet.Range(2, 13, MaxRows, 13);
            var subDepartmentValidation = subDepartmentCells.CreateDataValidation();
            subDepartmentValidation.List($"=INDIRECT({subHelperLetter}2)", true);
            subDepartmentValidation.ErrorStyle = XLErrorStyle.Stop;
            subDepartmentValidation.ErrorTitle = "Invalid Sub-Department";
            subDepartmentValidation.ErrorMessage = "Select a department and designation first. Sub-Department only lists values mapped to that pair.";
            subDepartmentValidation.ShowErrorMessage = true;
            subDepartmentValidation.ShowInputMessage = true;
            subDepartmentValidation.InputTitle = "Sub-Department";
            subDepartmentValidation.InputMessage = "Choose the department and designation in this row first. The list then shows only that designation's sub-departments.";
        }
        SetListValidation(14, 6, countBusinessUnits, "Business Unit");

        // Cascading Reporting Manager Code per (Department, Designation, Sub-Department)
        var mgrHelperUsed = false;
        if (mgrEligibilityByKey.Count > 0)
        {
            var mgrColCursor = (lookups.LastColumnUsed()?.ColumnNumber() ?? 20) + 1;
            var mgrSignatureToRange = new Dictionary<string, string>(StringComparer.Ordinal);
            var mgrRangeByKey = new List<(string Key, string RangeName)>();
            var mgrGroupIdx = 1;

            foreach (var (key, eligibility) in mgrEligibilityByKey)
            {
                List<string> allowedLabels;
                string signature;
                string prefix;

                if (!eligibility.RequiresReportingManager)
                {
                    allowedLabels = ["Not Required"];
                    signature = "__NOT_REQUIRED__";
                    prefix = "Mgr_NotReq";
                }
                else if (eligibility.Managers.Count > 0)
                {
                    allowedLabels = eligibility.Managers
                        .Select(m => managerLabelByCode.TryGetValue(m.Code, out var lbl) ? lbl : m.Code)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    signature = string.Join("\n", allowedLabels);
                    prefix = $"Mgr_{mgrGroupIdx}";
                }
                else
                {
                    continue;
                }

                if (!mgrSignatureToRange.TryGetValue(signature, out var rangeName))
                {
                    rangeName = ExcelListName(prefix, "", usedRangeNames);
                    mgrGroupIdx++;
                    lookups.Cell(1, mgrColCursor).Value = rangeName;
                    for (var r = 0; r < allowedLabels.Count; r++)
                        lookups.Cell(r + 2, mgrColCursor).Value = allowedLabels[r];
                    workbook.DefinedNames.Add(
                        rangeName,
                        lookups.Range(2, mgrColCursor, allowedLabels.Count + 1, mgrColCursor));
                    lookups.Column(mgrColCursor).Hide();
                    mgrColCursor++;
                    mgrSignatureToRange[signature] = rangeName;
                }

                mgrRangeByKey.Add((key, rangeName));
            }

            if (mgrRangeByKey.Count > 0)
            {
                mgrHelperUsed = true;
                var mgrMapKeyCol = mgrColCursor;
                var mgrMapRangeCol = mgrColCursor + 1;
                lookups.Cell(1, mgrMapKeyCol).Value = "OrgHierarchyKey";
                lookups.Cell(1, mgrMapRangeCol).Value = "ReportingManagerRange";
                for (var i = 0; i < mgrRangeByKey.Count; i++)
                {
                    lookups.Cell(i + 2, mgrMapKeyCol).Value = mgrRangeByKey[i].Key;
                    lookups.Cell(i + 2, mgrMapRangeCol).Value = mgrRangeByKey[i].RangeName;
                }
                lookups.Column(mgrMapKeyCol).Hide();
                lookups.Column(mgrMapRangeCol).Hide();

                var managerHelperCol = Headers.Length + 5;
                var mgrMapKeyLetter = lookups.Column(mgrMapKeyCol).ColumnLetter();
                var mgrMapRangeLetter = lookups.Column(mgrMapRangeCol).ColumnLetter();
                var mgrMapLastRow = mgrRangeByKey.Count + 1;
                for (var row = 2; row <= MaxRows; row++)
                {
                    sheet.Cell(row, managerHelperCol).FormulaA1 =
                        $"IF(OR(K{row}=\"\",L{row}=\"\"),\"\",IFERROR(VLOOKUP(K{row}&\"||\"&L{row}&\"||\"&M{row},Lookups!${mgrMapKeyLetter}$2:${mgrMapRangeLetter}${mgrMapLastRow},2,FALSE),\"\"))";
                }

                var mgrHelperLetter = sheet.Column(managerHelperCol).ColumnLetter();
                var managerCells = sheet.Range(2, 15, MaxRows, 15);
                var managerValidation = managerCells.CreateDataValidation();
                managerValidation.List($"=INDIRECT({mgrHelperLetter}2)", true);
                managerValidation.ErrorStyle = XLErrorStyle.Stop;
                managerValidation.ErrorTitle = "Invalid Reporting Manager";
                managerValidation.ErrorMessage = "Select an eligible reporting manager for this row's Department, Designation, and Sub-Department (or leave blank / 'Not Required' for Core).";
                managerValidation.ShowErrorMessage = true;
                managerValidation.ShowInputMessage = true;
                managerValidation.InputTitle = "Reporting Manager Code";
                managerValidation.InputMessage = "Only eligible active managers matching this row's hierarchy are listed. Leave blank or choose 'Not Required' for Core.";
            }
        }
        if (!mgrHelperUsed)
        {
            SetListValidation(15, 7, countManagers, "Reporting Manager Code");
        }

        SetListValidation(16, 8, countWorkLocations, "Work Location");
        SetListValidation(Headers.Length, loginAccessCol, countLoginAccess, "Login Access");

        // 3. Employment Information dropdowns
        SetListValidation(20, 9, countStatuses, "Employee Status");
        SetListValidation(21, 10, countWorkerTypes, "Worker Type");
        SetListValidation(22, 11, countBondDelivered, "Bond Delivered");
        SetListValidation(23, 12, countBondDurations, "Bond Duration (Months)");
        SetListValidation(25, 13, countBondStatuses, "Bond Status");

        // 4. Education & Experience dropdowns
        SetListValidation(26, 14, countGradDegrees, "Graduation Degree Name");
        SetListValidation(27, 15, countGradYears, "Graduation - Passing Year");
        SetListValidation(28, 16, countPostGradDegrees, "Post Graduation Degree Name");

        // Cascading Post Graduation - Passing Year (NA + strictly greater than Graduation - Passing Year)
        var pgBaseCol = (lookups.LastColumnUsed()?.ColumnNumber() ?? 20) + 1;
        var pgAllRangeName = ExcelListName("PGY_", "All", usedRangeNames);
        lookups.Cell(1, pgBaseCol).Value = pgAllRangeName;
        for (var i = 0; i < postGradYears.Length; i++)
            lookups.Cell(i + 2, pgBaseCol).Value = postGradYears[i];
        workbook.DefinedNames.Add(
            pgAllRangeName,
            lookups.Range(2, pgBaseCol, postGradYears.Length + 1, pgBaseCol));
        lookups.Column(pgBaseCol).Hide();

        var pgColCursor = pgBaseCol + 1;
        var pgRangeByYear = new List<(string GradYear, string RangeName)>();
        foreach (var gradYearStr in gradYears)
        {
            if (!int.TryParse(gradYearStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gradYr))
                continue;
            var allowedYears = new[] { "NA" }
                .Concat(gradYears.Where(y =>
                    int.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out var py) && py > gradYr))
                .ToArray();
            var rangeName = ExcelListName("PGY_", gradYearStr, usedRangeNames);
            lookups.Cell(1, pgColCursor).Value = rangeName;
            for (var r = 0; r < allowedYears.Length; r++)
                lookups.Cell(r + 2, pgColCursor).Value = allowedYears[r];
            workbook.DefinedNames.Add(
                rangeName,
                lookups.Range(2, pgColCursor, allowedYears.Length + 1, pgColCursor));
            lookups.Column(pgColCursor).Hide();
            pgRangeByYear.Add((gradYearStr, rangeName));
            pgColCursor++;
        }

        var pgMapKeyCol = pgColCursor;
        var pgMapRangeCol = pgColCursor + 1;
        lookups.Cell(1, pgMapKeyCol).Value = "GradYear";
        lookups.Cell(1, pgMapRangeCol).Value = "PostGradYearRange";
        for (var i = 0; i < pgRangeByYear.Count; i++)
        {
            lookups.Cell(i + 2, pgMapKeyCol).Value = pgRangeByYear[i].GradYear;
            lookups.Cell(i + 2, pgMapRangeCol).Value = pgRangeByYear[i].RangeName;
        }
        lookups.Column(pgMapKeyCol).Hide();
        lookups.Column(pgMapRangeCol).Hide();

        var gradYearColLetter = sheet.Column(27).ColumnLetter();
        var postGradHelperCol = Headers.Length + 4;
        var pgMapKeyLetter = lookups.Column(pgMapKeyCol).ColumnLetter();
        var pgMapRangeLetter = lookups.Column(pgMapRangeCol).ColumnLetter();
        var pgMapLastRow = pgRangeByYear.Count + 1;
        for (var row = 2; row <= MaxRows; row++)
        {
            sheet.Cell(row, postGradHelperCol).FormulaA1 =
                $"IF(OR({gradYearColLetter}{row}=\"\",{gradYearColLetter}{row}=\"NA\"),\"{pgAllRangeName}\",IFERROR(VLOOKUP(TEXT({gradYearColLetter}{row},\"0\"),Lookups!${pgMapKeyLetter}$2:${pgMapRangeLetter}${pgMapLastRow},2,FALSE),\"{pgAllRangeName}\"))";
        }
        var pgHelperLetter = sheet.Column(postGradHelperCol).ColumnLetter();
        var postGradYearCells = sheet.Range(2, 29, MaxRows, 29);
        var postGradYearValidation = postGradYearCells.CreateDataValidation();
        postGradYearValidation.List($"=INDIRECT({pgHelperLetter}2)", true);
        postGradYearValidation.ErrorStyle = XLErrorStyle.Stop;
        postGradYearValidation.ErrorTitle = "Invalid Post Graduation Year";
        postGradYearValidation.ErrorMessage = "Post Graduation - Passing Year must be 'NA' or strictly later than Graduation - Passing Year.";
        postGradYearValidation.ShowErrorMessage = true;
        postGradYearValidation.ShowInputMessage = true;
        postGradYearValidation.InputTitle = "Post Graduation - Passing Year";
        postGradYearValidation.InputMessage = "Select 'NA' or a passing year strictly after Graduation - Passing Year.";

        SetListValidation(30, 18, countExpTypes, "Exp / Fresher");
        SetListValidation(32, 19, countExpMonths, "Prior Total Exp (Months)");
        SetListValidation(34, 19, countExpMonths, "Prior Relevant Exp (Months)");

        sheet.SheetView.FreezeRows(1);
        sheet.Range(1, 1, 1, Headers.Length).SetAutoFilter();
        sheet.Columns(1, Headers.Length).AdjustToContents(1, 40);
        sheet.Column(Headers.Length + 1).Hide();
        sheet.Column(Headers.Length + 2).Hide();
        sheet.Column(Headers.Length + 3).Hide();
        sheet.Column(Headers.Length + 4).Hide();
        sheet.Column(Headers.Length + 5).Hide();

        // ── Sheet 3: Instructions ──
        var notes = workbook.Worksheets.Add("Instructions");
        notes.Row(1).Height = 24;
        notes.Cell(1, 1).Value = "How to use this Bulk Upload Template";
        notes.Cell(1, 1).Style.Font.Bold = true;
        notes.Cell(1, 1).Style.Font.FontSize = 14;

        // Visual alert banner for mandatory fields
        notes.Row(3).Height = 24;
        var alertCell = notes.Cell(3, 1);
        alertCell.Value = "MANDATORY FIELDS: Highlighted in RED with an asterisk (*) on the Employees sheet. All red fields are strictly required.";
        alertCell.Style.Font.Bold = true;
        alertCell.Style.Font.FontSize = 11;
        alertCell.Style.Font.FontColor = XLColor.FromHtml("#991B1B");
        alertCell.Style.Fill.BackgroundColor = XLColor.FromHtml("#FEE2E2");
        alertCell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        alertCell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#EF4444");

        string[] instructions =
        [
            "1. Header Row: Keep the header row exactly as provided on the Employees sheet. Columns highlighted in RED with an asterisk (*) are mandatory.",
            "2. File Format: Upload .xlsx files only. Other file formats are rejected.",
            "3. Form Sections: The template strictly reflects the 4 canonical sections of the Onboarding Form (Personal Info, Organization Assignment, Employment Info, Education & Experience).",
            "4. Required Fields (19): TK ID, First Name, Last Name, Work Email, Phone (Personal), Current address - Railway Station, Emergency Contact Name, Emergency Contact Number, Relation with Emergency Contact, Department, Designation, Reporting Manager Code (not applicable for Core department), Work Location, Date of Joining, Employee Status, Worker Type, Bond Delivered, Exp / Fresher, Login Access.",
            "5. Reporting Manager: The dropdown automatically filters to eligible active senior-level reporting managers matching the row's Department, Designation, and Sub-Department hierarchy (excluding Interns and inactive staff). For Core department roles, leave Reporting Manager Code blank or select 'Not Required'.",
            "6. Dropdown Validation: Every dropdown column is strictly restricted to allowed options. Designation only lists titles under the Department selected on that same row (Intern is excluded for Core). Sub-Department only lists values mapped to that row's Department and Designation. Reporting Manager Code cascades from Department, Designation, and Sub-Department. Post Graduation - Passing Year only lists 'NA' and years strictly later than Graduation - Passing Year.",
            "7. Dynamic Masters & Automatic Role Mapping: The Lookups sheet reflects live masters from the system. Department, Designation, and Sub-Department are written on the same row so each sub-department belongs to one designation. Roles (On Floor Role and RBAC Role) are automatically mapped based on Department & Designation according to company master hierarchy. Sub-Department is optional and auto-assigned if omitted.",
            "8. Date Format: Dates must be formatted as dd-mm-yyyy (e.g. 18-09-2026), the same way dates appear in the web app.",
            "9. Phone Numbers: Must be valid 10-digit mobile numbers without country code prefix.",
            "10. Experience: If Prior Total and Relevant Exp Years and Months are provided, they are formatted automatically (e.g. '2 yrs 6 mos').",
            "11. Maximum Rows: Up to 500 rows can be imported in a single upload file.",
            "12. Login Access: Required. Choose \"Employee and login\" to create a sign-in account, or \"Employee only\" to keep the person in the directory.",
        ];

        for (var i = 0; i < instructions.Length; i++)
        {
            var cell = notes.Cell(i + 5, 1);
            cell.Value = instructions[i];
            cell.Style.Font.FontSize = 11;
        }

        notes.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Excel named range. Names cannot contain spaces or punctuation.</summary>
    private static string ExcelListName(string prefix, string source, HashSet<string> used)
    {
        var builder = new StringBuilder(prefix);
        foreach (var ch in source.Trim())
            builder.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        var name = builder.ToString();
        while (name.Contains("__", StringComparison.Ordinal))
            name = name.Replace("__", "_", StringComparison.Ordinal);
        name = name.Trim('_');
        if (name.Length <= prefix.Trim('_').Length) name = prefix.Trim('_') + "_List";
        if (name.Length > 200) name = name[..200];
        var candidate = name;
        var suffix = 2;
        while (!used.Add(candidate))
            candidate = $"{name}_{suffix++}";
        return candidate;
    }

    /// <summary>Excel named range for one department's designation list. Names cannot contain spaces.</summary>
    private static string DesignationRangeName(string department, HashSet<string> used) =>
        ExcelListName("Desig_", department, used);

    internal static bool IsCoreIntern(string? departmentName, string? designationName) =>
        string.Equals(departmentName?.Trim(), "Core", StringComparison.OrdinalIgnoreCase)
        && string.Equals(designationName?.Trim(), "Intern", StringComparison.OrdinalIgnoreCase);

    private static List<string> SplitSubDepartments(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        return raw.Split(',')
            .Select(part => part.Trim())
            .Where(part => part.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

internal sealed class EmployeeBulkImporter(AppDbContext db, EmployeeService employees)
{
    public async Task<EmployeeBulkUploadResult> ImportAsync(Stream stream, string? originalFileName = null, CancellationToken ct = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var createdEntries = new List<BulkCreatedEmployeeEntry>();

        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(stream);
        }
        catch (Exception ex)
        {
            WriteFatalErrorLog(originalFileName, "Could not read the file. Upload a valid Excel (.xlsx) workbook. Reason: " + ex.Message);
            throw new ConflictException("Could not read the file. Upload a valid Excel (.xlsx) workbook.");
        }

        using (workbook)
        {
            var sheet = workbook.Worksheets.FirstOrDefault(w =>
                w.Name.Equals("Employees", StringComparison.OrdinalIgnoreCase))
                ?? workbook.Worksheets.FirstOrDefault(w =>
                    !w.Name.Equals("Instructions", StringComparison.OrdinalIgnoreCase)
                    && !w.Name.Equals("Lookups", StringComparison.OrdinalIgnoreCase))
                ?? workbook.Worksheets.FirstOrDefault();

            if (sheet is null)
            {
                WriteFatalErrorLog(originalFileName, "The Excel file has no worksheets.");
                throw new ConflictException("The Excel file has no worksheets.");
            }

            var headerMap = ReadHeaders(sheet);
            if (!headerMap.ContainsKey("employeecode")
                || !headerMap.ContainsKey("firstname")
                || !headerMap.ContainsKey("lastname")
                || !headerMap.ContainsKey("workemail"))
            {
                var msg = "The Excel file is missing required columns: TK ID, First Name, Last Name, Work Email. Download the sample and try again.";
                WriteFatalErrorLog(originalFileName, msg);
                throw new ConflictException(msg);
            }

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
            if (lastRow < 2)
            {
                WriteAuditLog(originalFileName, 0, 0, [], [], stopwatch.Elapsed);
                return new EmployeeBulkUploadResult(0, 0, []);
            }

            var departments = await db.Departments.ToListAsync(ct);
            var designations = await db.Designations
                .Include(d => d.DefaultRole)
                .ToListAsync(ct);
            var orgRoleMaps = await OrgRoleMatrixSync.LoadByDesignationAsync(db, ct);
            var employeeStatuses = await db.EmployeeStatuses.ToListAsync(ct);
            var managers = await db.Employees
                .Select(e => new { e.Id, e.EmployeeCode, Name = e.FirstName + " " + e.LastName })
                .ToListAsync(ct);
            var addressCityRows = await db.AddressCities
                .Where(c => c.IsActive)
                .Select(c => c.Name)
                .ToListAsync(ct);
            var addressCities = new HashSet<string>(
                addressCityRows.Count > 0 ? addressCityRows : AddressCityCatalog.Names,
                StringComparer.OrdinalIgnoreCase);

            var snapshot = await EmployeeIdentityGuard.LoadBulkSnapshotAsync(db, ct);
            var errors = new List<EmployeeBulkRowError>();
            var pending = new List<(int ExcelRow, string Code, CreateEmployeeRequest Request)>();
            var rawHeaderMap = BulkExcelHelper.ReadHeaders(sheet);
            var rawRows = new List<(int RowNumber, Dictionary<string, string> RawCells)>();
            var dataRows = 0;

            for (var excelRow = 2; excelRow <= lastRow; excelRow++)
            {
                var row = sheet.Row(excelRow);
                if (row.IsEmpty()) continue;

                dataRows++;
                if (dataRows > EmployeeBulkWorkbook.MaxRows)
                {
                    errors.Add(new EmployeeBulkRowError(
                        excelRow, null, $"Only the first {EmployeeBulkWorkbook.MaxRows} rows can be imported.", $"Row {excelRow}", "Row Limit"));
                    continue;
                }

                var values = ReadRow(row, headerMap);
                var code = GetValue(values, "employeecode");
                var firstName = GetValue(values, "firstname");
                var lastName = GetValue(values, "lastname");
                var workEmail = GetValue(values, "workemail");

                if (string.IsNullOrWhiteSpace(code)
                    && string.IsNullOrWhiteSpace(firstName)
                    && string.IsNullOrWhiteSpace(lastName)
                    && string.IsNullOrWhiteSpace(workEmail))
                {
                    continue;
                }

                rawRows.Add((excelRow, BulkExcelHelper.ReadRowByHeaders(row, rawHeaderMap)));

                var fullNameLabel = $"{firstName} {lastName}".Trim();
                var recordLabel = !string.IsNullOrWhiteSpace(fullNameLabel)
                    ? (!string.IsNullOrWhiteSpace(code) ? $"{fullNameLabel} ({code})" : fullNameLabel)
                    : NullIfEmpty(code) ?? $"Row {excelRow}";

                var rowFieldErrors = new List<(string? Field, string Message)>();
                void AddErr(string? field, string msg) => rowFieldErrors.Add((field, msg));

                if (string.IsNullOrWhiteSpace(code)) AddErr("TK ID", "TK ID is required.");
                else if (!EmployeeCodeRules.IsValid(code)) AddErr("TK ID", EmployeeCodeRules.FormatMessage + ".");
                if (string.IsNullOrWhiteSpace(firstName)) AddErr("First Name", "First Name is required.");
                if (string.IsNullOrWhiteSpace(lastName)) AddErr("Last Name", "Last Name is required.");
                if (string.IsNullOrWhiteSpace(workEmail)) AddErr("Work Email", "Work Email is required.");
                else if (!EmailRules.IsValid(workEmail)) AddErr("Work Email", "Work Email is not a valid email address.");

                var personalEmail = GetValue(values, "personalemail");
                if (!string.IsNullOrWhiteSpace(personalEmail) && !EmailRules.IsValid(personalEmail))
                    AddErr("Personal Email", "Personal Email is not a valid email address.");

                var phone = GetValue(values, "phone");
                if (string.IsNullOrWhiteSpace(phone))
                    AddErr("Phone (Personal)", "Phone (Personal) is required.");
                else if (!PhoneRules.IsValid(phone))
                    AddErr("Phone (Personal)", "Phone must be a valid 10-digit Indian mobile number.");

                var address = GetValue(values, "address");
                if (string.IsNullOrWhiteSpace(address))
                    AddErr("Current address - Railway Station", "Current address - Railway Station is required.");
                else if (!addressCities.Contains(address.Trim()))
                    AddErr("Current address - Railway Station", $"Current address - Railway Station '{address.Trim()}' is not in the master list.");
                var altPhone = GetValue(values, "altphone");
                if (!string.IsNullOrWhiteSpace(altPhone) && !PhoneRules.IsValid(altPhone))
                    AddErr("Alternate Contact Number", "Alternate Phone must be a valid 10-digit Indian mobile number.");

                var emergencyContactName = GetValue(values, "emergencycontactname");
                if (string.IsNullOrWhiteSpace(emergencyContactName))
                    AddErr("Emergency Contact Name", "Emergency Contact Name is required.");

                var emergencyContact = GetValue(values, "emergencycontact");
                if (string.IsNullOrWhiteSpace(emergencyContact))
                    AddErr("Emergency Contact Number", "Emergency Contact Number is required.");
                else if (!PhoneRules.IsValid(emergencyContact))
                    AddErr("Emergency Contact Number", "Emergency Contact Number must be a valid 10-digit Indian mobile number.");
                else if (PhoneRules.IsSame(phone, emergencyContact))
                    AddErr("Emergency Contact Number", "Phone (Personal) and Emergency Contact Number should be different.");

                var emergencyRelation = GetValue(values, "emergencycontactrelation");
                if (string.IsNullOrWhiteSpace(emergencyRelation))
                    AddErr("Relation with Emergency Contact", "Relation with Emergency Contact is required.");

                ValidateEducationYears(
                    NullIfEmpty(GetValue(values, "graddegree")),
                    NullIfEmpty(GetValue(values, "gradyear")),
                    NullIfEmpty(GetValue(values, "postgraddegree")),
                    NullIfEmpty(GetValue(values, "postgradyear")),
                    AddErr);

                var identity = new EmployeeIdentity(
                    code,
                    EmployeeIdentityGuard.NormalizeEmail(workEmail),
                    EmployeeIdentityGuard.NormalizeEmail(personalEmail),
                    PhoneRules.NullIfEmpty(phone),
                    PhoneRules.NullIfEmpty(altPhone),
                    null,
                    null,
                    null);

                foreach (var conflictMsg in snapshot.BulkConflicts(identity))
                {
                    var conflictField = conflictMsg.Contains("employee ID", StringComparison.OrdinalIgnoreCase)
                        ? "TK ID"
                        : conflictMsg.Contains("email", StringComparison.OrdinalIgnoreCase)
                            ? "Work Email"
                            : conflictMsg.Contains("phone", StringComparison.OrdinalIgnoreCase)
                                ? "Phone (Personal)"
                                : "Duplicate";
                    AddErr(conflictField, conflictMsg);
                }

                Guid? departmentId = null;
                var departmentName = GetValue(values, "department");
                if (string.IsNullOrWhiteSpace(departmentName))
                {
                    AddErr("Department", "Department is required.");
                }
                else
                {
                    var dept = departments.FirstOrDefault(d =>
                        d.Name.Equals(departmentName, StringComparison.OrdinalIgnoreCase));
                    if (dept is null) AddErr("Department", $"Department '{departmentName}' was not found.");
                    else departmentId = dept.Id;
                }

                Guid? designationId = null;
                MstDesignation? matchedDesig = null;
                var designationName = GetValue(values, "designation");
                if (string.IsNullOrWhiteSpace(designationName))
                {
                    AddErr("Designation", "Designation is required.");
                }
                else if (EmployeeBulkWorkbook.IsCoreIntern(departmentName, designationName))
                {
                    AddErr("Designation", "Intern designation is not available under Core department.");
                }
                else
                {
                    var matches = designations.Where(d =>
                        d.Name.Equals(designationName, StringComparison.OrdinalIgnoreCase));
                    matchedDesig = departmentId is Guid deptId
                        ? matches.FirstOrDefault(d => d.DepartmentId == deptId)
                        : matches.FirstOrDefault();
                    if (matchedDesig is null && departmentId is not null && matches.Any())
                        AddErr("Designation", $"Designation '{designationName}' is not under department '{departmentName}'.");
                    else if (matchedDesig is null)
                        AddErr("Designation", $"Designation '{designationName}' was not found.");
                    else designationId = matchedDesig.Id;
                }

                var roleName = GetValue(values, "role");
                if (matchedDesig is not null)
                {
                    if (orgRoleMaps.TryGetValue(matchedDesig.Id, out var map))
                    {
                        if (map.RbacRole is not null)
                        {
                            roleName = map.RbacRole.Name;
                        }
                    }
                    else if (matchedDesig.DefaultRole is not null)
                    {
                        roleName = matchedDesig.DefaultRole.Name;
                    }
                }

                var subDepartmentVal = GetValue(values, "subdepartment");
                if (matchedDesig is not null && !string.IsNullOrWhiteSpace(matchedDesig.SubDepartment))
                {
                    var allowedSubDepts = matchedDesig.SubDepartment
                        .Split(',')
                        .Select(s => s.Trim())
                        .Where(s => s.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (allowedSubDepts.Count > 0)
                    {
                        if (string.IsNullOrWhiteSpace(subDepartmentVal))
                        {
                            subDepartmentVal = allowedSubDepts[0];
                        }
                        else
                        {
                            var matchedSub = allowedSubDepts.FirstOrDefault(s =>
                                s.Equals(subDepartmentVal.Trim(), StringComparison.OrdinalIgnoreCase));
                            if (matchedSub is not null)
                                subDepartmentVal = matchedSub;
                            else
                                AddErr("Sub-Department",
                                    $"Sub-Department '{subDepartmentVal.Trim()}' is not mapped to designation '{matchedDesig.Name}'.");
                        }
                    }
                }

                Guid? reportingManagerId = null;
                var isCoreDepartment = string.Equals(departmentName?.Trim(), "Core", StringComparison.OrdinalIgnoreCase);
                var managerCode = GetValue(values, "reportingmanagercode");
                var hasManagerSelection = !IsNoManagerPlaceholder(managerCode);
                if (hasManagerSelection)
                {
                    if (isCoreDepartment)
                    {
                        AddErr("Reporting Manager Code", "Core department does not have a reporting manager.");
                    }
                    else
                    {
                        var managerCodePart = managerCode.Contains(" - ")
                            ? managerCode.Split(" - ")[0].Trim()
                            : managerCode.Trim();

                        var manager = managers.FirstOrDefault(m =>
                            m.EmployeeCode.Equals(managerCode, StringComparison.OrdinalIgnoreCase)
                            || m.EmployeeCode.Equals(managerCodePart, StringComparison.OrdinalIgnoreCase)
                            || m.Name.Equals(managerCode, StringComparison.OrdinalIgnoreCase)
                            || $"{m.EmployeeCode} - {m.Name}".Equals(managerCode, StringComparison.OrdinalIgnoreCase));
                        if (manager is null) AddErr("Reporting Manager Code", $"Reporting manager '{managerCode}' was not found.");
                        else
                        {
                            reportingManagerId = manager.Id;
                            if (departmentId.HasValue && designationId.HasValue)
                            {
                                var hierarchyErr = await ReportingHierarchyResolver.CheckAssignmentErrorAsync(
                                    db,
                                    departmentId,
                                    designationId,
                                    NullIfEmpty(subDepartmentVal),
                                    reportingManagerId,
                                    excludeEmployeeId: null,
                                    ct);
                                if (!string.IsNullOrWhiteSpace(hierarchyErr))
                                    AddErr("Reporting Manager Code", hierarchyErr);
                            }
                        }
                    }
                }
                else if (departmentId.HasValue && designationId.HasValue && !isCoreDepartment)
                {
                    var eligibility = await ReportingHierarchyResolver.GetEligibilityAsync(
                        db,
                        departmentId,
                        designationId,
                        NullIfEmpty(subDepartmentVal),
                        excludeEmployeeCode: null,
                        excludeEmployeeId: null,
                        ct);
                    if (eligibility.RequiresReportingManager)
                    {
                        AddErr("Reporting Manager Code",
                            string.IsNullOrWhiteSpace(eligibility.EmptyReason)
                                ? "Reporting Manager Code is required."
                                : eligibility.EmptyReason);
                    }
                }

                var workLocationVal = GetValue(values, "worklocation");
                if (string.IsNullOrWhiteSpace(workLocationVal))
                    AddErr("Work Location", "Work Location is required.");
                else if (workLocationVal.Trim().Equals("Onsite", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrWhiteSpace(GetValue(values, "projectsite")))
                    AddErr("Location (Onsite)", "Location (Onsite) is required when Work Location is Onsite.");

                var joiningDateRaw = GetValue(values, "joiningdate");
                if (string.IsNullOrWhiteSpace(joiningDateRaw))
                    AddErr("Date of Joining", "Date of Joining is required.");
                else if (ParseDate(joiningDateRaw) is null)
                    AddErr("Date of Joining", "Date of Joining must be a valid date in dd-mm-yyyy format.");

                Guid? employeeStatusId = null;
                var statusName = GetValue(values, "status");
                if (string.IsNullOrWhiteSpace(statusName))
                {
                    AddErr("Employee Status", "Employee Status is required.");
                }
                else
                {
                    var st = employeeStatuses.FirstOrDefault(s =>
                        s.Name.Equals(statusName, StringComparison.OrdinalIgnoreCase));
                    if (st is null)
                        AddErr("Employee Status", $"Employee Status '{statusName}' was not found.");
                    else
                    {
                        employeeStatusId = st.Id;
                        statusName = st.Name;
                    }
                }

                if (string.IsNullOrWhiteSpace(GetValue(values, "workertype")))
                    AddErr("Worker Type", "Worker Type is required.");
                if (string.IsNullOrWhiteSpace(GetValue(values, "bonddelivered")))
                    AddErr("Bond Delivered", "Bond Delivered is required.");
                if (string.IsNullOrWhiteSpace(GetValue(values, "exptype")))
                    AddErr("Exp / Fresher", "Exp / Fresher is required.");

                var loginAccess = GetValue(values, "loginaccess");
                bool createLogin;
                if (loginAccess.Equals("Employee only", StringComparison.OrdinalIgnoreCase))
                {
                    createLogin = false;
                }
                else if (loginAccess.Equals("Employee and login", StringComparison.OrdinalIgnoreCase))
                {
                    createLogin = true;
                }
                else
                {
                    AddErr("Login Access", "Login Access is required. Choose \"Employee and login\" or \"Employee only\".");
                    createLogin = false;
                }

                if (rowFieldErrors.Count > 0)
                {
                    foreach (var (field, msg) in rowFieldErrors)
                    {
                        errors.Add(new EmployeeBulkRowError(excelRow, NullIfEmpty(code), msg, recordLabel, field));
                    }
                    snapshot.AddBulkKeys(identity.EmployeeCode, identity.WorkEmail, identity.Phone);
                    continue;
                }

                snapshot.AddBulkKeys(identity.EmployeeCode, identity.WorkEmail, identity.Phone);

                // Experience mapping
                var totalYearsStr = GetValue(values, "priortotalexpyears");
                var totalMonthsStr = GetValue(values, "priortotalexpmonths");
                var relYearsStr = GetValue(values, "priorrelevantexpyears");
                var relMonthsStr = GetValue(values, "priorrelevantexpmonths");

                string? priorTotalExp = null;
                if (!string.IsNullOrWhiteSpace(totalYearsStr) || !string.IsNullOrWhiteSpace(totalMonthsStr))
                {
                    var y = int.TryParse(totalYearsStr, out var ty) ? ty : 0;
                    var m = int.TryParse(totalMonthsStr, out var tm) ? tm : 0;
                    priorTotalExp = (y == 0 && m == 0) ? "0" : $"{y} yrs {m} mos";
                }

                string? priorRelevantExp = null;
                if (!string.IsNullOrWhiteSpace(relYearsStr) || !string.IsNullOrWhiteSpace(relMonthsStr))
                {
                    var ry = int.TryParse(relYearsStr, out var rty) ? rty : 0;
                    var rm = int.TryParse(relMonthsStr, out var rtm) ? rtm : 0;
                    priorRelevantExp = (ry == 0 && rm == 0) ? "0" : $"{ry} yrs {rm} mos";
                }

                var expType = NullIfEmpty(GetValue(values, "exptype")) ?? "Fresher";
                if (expType == "Fresher")
                {
                    priorTotalExp = "0";
                    priorRelevantExp = "0";
                }

                var experienceString = expType == "Fresher"
                    ? "Fresher"
                    : $"{priorTotalExp ?? "0"} (Relevant: {priorRelevantExp ?? "0"})";

                // Education mapping
                var gradDegree = NullIfEmpty(GetValue(values, "graddegree"));
                var gradYear = NullIfEmpty(GetValue(values, "gradyear"));
                var postGradDegree = NullIfEmpty(GetValue(values, "postgraddegree"));
                var postGradYear = NullIfEmpty(GetValue(values, "postgradyear"));

                string? educationString = null;
                if (!string.IsNullOrWhiteSpace(gradDegree))
                {
                    educationString = gradDegree + (!string.IsNullOrWhiteSpace(gradYear) && gradYear != "NA" ? $" ({gradYear})" : "");
                    if (!string.IsNullOrWhiteSpace(postGradDegree) && postGradDegree != "NA")
                    {
                        educationString += $", {postGradDegree}" + (!string.IsNullOrWhiteSpace(postGradYear) && postGradYear != "NA" ? $" ({postGradYear})" : "");
                    }
                }

                // Worker Type & Bond mapping
                var workerType = NullIfEmpty(GetValue(values, "workertype")) ?? "Permanent";
                var bondDelivered = NullIfEmpty(GetValue(values, "bonddelivered")) ?? "No";
                var bondDurationStr = GetValue(values, "bonddurationmonths");
                int? bondDurationMonths = (bondDelivered == "Yes" && int.TryParse(bondDurationStr, out var bdm))
                    ? bdm
                    : (bondDelivered == "Yes" ? 24 : 0);

                var joiningDate = ParseDate(GetValue(values, "joiningdate"));
                var bondExpiryDate = ParseDate(GetValue(values, "bondexpirydate"));
                if (bondExpiryDate == null && bondDelivered == "Yes" && joiningDate.HasValue && bondDurationMonths > 0)
                {
                    bondExpiryDate = joiningDate.Value.AddMonths(bondDurationMonths.Value);
                }

                var bondStatus = NullIfEmpty(GetValue(values, "bondstatus"));
                if (string.IsNullOrWhiteSpace(bondStatus))
                {
                    if (bondDelivered != "Yes")
                        bondStatus = "No Bond";
                    else if (bondExpiryDate.HasValue && bondExpiryDate.Value < DateOnly.FromDateTime(DateTime.UtcNow))
                        bondStatus = "Completed";
                    else
                        bondStatus = "Active";
                }

                var category = workerType == "Intern"
                    ? "Intern - Paid"
                    : workerType == "Contract"
                        ? "Contract-based"
                        : (bondDelivered == "Yes" ? "Permanent - Bond" : "Permanent - Without Bond");

                var request = new CreateEmployeeRequest(
                    EmployeeCode: code.Trim(),
                    FirstName: firstName.Trim(),
                    LastName: lastName.Trim(),
                    WorkEmail: workEmail.Trim(),
                    PersonalEmail: NullIfEmpty(personalEmail),
                    Phone: PhoneRules.NullIfEmpty(phone),
                    AltPhone: PhoneRules.NullIfEmpty(altPhone),
                    Gender: null,
                    DateOfBirth: null,
                    Address: NullIfEmpty(GetValue(values, "address")),
                    EmergencyContact: PhoneRules.NullIfEmpty(GetValue(values, "emergencycontact")),
                    EmergencyContactName: NullIfEmpty(GetValue(values, "emergencycontactname")),
                    MaritalStatus: null,
                    Nationality: null,
                    NationalityId: null,
                    DepartmentId: departmentId,
                    DesignationId: designationId,
                    Role: NullIfEmpty(roleName),
                    JobRoleId: null,
                    ReportingManagerId: reportingManagerId,
                    BusinessUnit: NullIfEmpty(GetValue(values, "businessunit")),
                    WorkLocation: NullIfEmpty(GetValue(values, "worklocation")),
                    OfficeBranch: null,
                    Category: category,
                    Team: null,
                    JoiningDate: joiningDate,
                    Status: NullIfEmpty(statusName) ?? "Active",
                    ConfirmationStatus: NullIfEmpty(statusName) ?? "Active",
                    ProbationStatus: (statusName == "Active - Probation" ? "Ongoing" : "Completed"),
                    Experience: experienceString,
                    PreviousCompany: null,
                    EmploymentType: workerType,
                    ContractType: null,
                    BondStatus: bondStatus,
                    NoticePeriod: null,
                    ProjectSite: NullIfEmpty(GetValue(values, "projectsite")),
                    AssetId: NullIfEmpty(GetValue(values, "assetid")),
                    ExitType: "NA",
                    ExitReason: "NA",
                    Education: educationString,
                    Skills: null,
                    Certifications: SplitList(GetValue(values, "certifications")),
                    Languages: null,
                    KpiScore: null,
                    QuarterlyKpi: null,
                    AnnualRating: null,
                    GoalCompletion: null,
                    Attendance: null,
                    ReportingEfficiency: null,
                    PromotionReadiness: null,
                    ManagerFeedback: null,
                    Pan: null,
                    BankAccount: null,
                    SalaryBand: null,
                    PfUan: null,
                    TaxRegime: null,
                    ComplianceStatus: null,
                    SalaryBandId: null,
                    ProbationPeriod: null,
                    Aadhaar: null,
                    EmployeeStatusId: employeeStatusId,
                    BondDelivered: bondDelivered,
                    BondDurationMonths: bondDurationMonths,
                    BondExpiryDate: bondExpiryDate,
                    EmergencyContactRelation: NullIfEmpty(GetValue(values, "emergencycontactrelation")),
                    PmoDepartment: null,
                    SubDepartment: NullIfEmpty(subDepartmentVal),
                    BillableStatus: null,
                    ClientLocation: null,
                    ProjectType: null,
                    ProjectAllocated: null,
                    ClientEngManagerMapping: null,
                    GradDegree: gradDegree,
                    GradYear: gradYear,
                    PostGradDegree: postGradDegree,
                    PostGradYear: postGradYear,
                    ExpType: expType,
                    PriorTotalExp: priorTotalExp,
                    PriorRelevantExp: priorRelevantExp,
                    CreateLogin: createLogin);

                pending.Add((excelRow, code.Trim(), request));
            }

            // One invalid row rejects the file. Valid rows are not saved.
            if (errors.Count > 0)
            {
                stopwatch.Stop();
                WriteAuditLog(originalFileName, dataRows, 0, errors, createdEntries, stopwatch.Elapsed);
                return BuildFailedResult(errors, rawRows);
            }

            var created = 0;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                foreach (var item in pending)
                {
                    var createdEmp = await employees.CreateEmployeeForBulkAsync(item.Request, ct);
                    created++;
                    createdEntries.Add(new BulkCreatedEmployeeEntry(
                        item.ExcelRow,
                        createdEmp.Id,
                        createdEmp.EmployeeCode,
                        $"{createdEmp.FirstName} {createdEmp.LastName}".Trim(),
                        createdEmp.WorkEmail,
                        createdEmp.Department ?? "N/A",
                        createdEmp.Designation ?? "N/A",
                        createdEmp.Role ?? "N/A",
                        createdEmp.Status ?? "Active"));
                }

                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync(ct);
                var failedIndex = created;
                created = 0;
                createdEntries.Clear();
                var failed = failedIndex >= 0 && failedIndex < pending.Count
                    ? pending[failedIndex]
                    : pending.FirstOrDefault();
                var message = ex is ConflictException conflict
                    ? conflict.Message
                    : ex.InnerException?.Message ?? ex.Message;
                var fullName = $"{failed.Request.FirstName} {failed.Request.LastName}".Trim();
                errors.Add(new EmployeeBulkRowError(
                    failed.ExcelRow == 0 ? 0 : failed.ExcelRow,
                    failed.Code,
                    "Nothing was saved. " + message,
                    string.IsNullOrWhiteSpace(fullName) ? failed.Code : $"{fullName} ({failed.Code})",
                    "Duplicate / Constraint"));
            }

            stopwatch.Stop();
            WriteAuditLog(originalFileName, dataRows, created, errors, createdEntries, stopwatch.Elapsed);
            return errors.Count > 0
                ? BuildFailedResult(errors, rawRows)
                : new EmployeeBulkUploadResult(created, 0, []);
        }
    }

    private static EmployeeBulkUploadResult BuildFailedResult(
        IReadOnlyList<EmployeeBulkRowError> errors,
        IReadOnlyList<(int RowNumber, Dictionary<string, string> RawCells)> rawRows)
    {
        var failedRowCount = errors.Select(e => e.Row).Distinct().Count();
        var bulkErrors = errors
            .Select(e => new BulkRowError(e.Row, e.RecordLabel ?? e.EmployeeCode, e.Field, e.Message))
            .ToList();
        var errorReportBase64 = BulkExcelHelper.BuildErrorReportBase64(
            bulkErrors,
            EmployeeBulkWorkbook.Headers,
            rawRows);
        return new EmployeeBulkUploadResult(
            0,
            failedRowCount,
            errors,
            errorReportBase64,
            "resources-bulk-error-report.xlsx");
    }

    private static void WriteAuditLog(
            string? originalFileName,
            int totalRows,
            int createdCount,
            List<EmployeeBulkRowError> errors,
            List<BulkCreatedEmployeeEntry> createdEntries,
            TimeSpan elapsed)
        {
            try
            {
                var nowUtc = DateTime.UtcNow;
                var timestamp = nowUtc.ToString("yyyyMMdd-HHmmss");
                var sb = new StringBuilder();

                sb.AppendLine("===========================================================================================");
                sb.AppendLine("TRACKERPRO BULK UPLOAD DATABASE AUDIT LOG");
                sb.AppendLine($"Timestamp (UTC)   : {nowUtc:yyyy-MM-dd HH:mm:ss} UTC");
                sb.AppendLine($"Timestamp (Local) : {nowUtc.ToLocalTime():dd-MM-yyyy HH:mm:ss}");
                sb.AppendLine($"Source File       : {originalFileName ?? "Unknown"}");
                sb.AppendLine("===========================================================================================");
                sb.AppendLine();
                sb.AppendLine("EXECUTION SUMMARY:");
                sb.AppendLine($"Total Rows Processed : {totalRows}");
                sb.AppendLine($"Successfully Inserted: {createdCount}");
                sb.AppendLine($"Failed / Skipped     : {errors.Count}");
                sb.AppendLine($"Execution Duration   : {elapsed.TotalMilliseconds:F0} ms");
                sb.AppendLine();

                sb.AppendLine("-------------------------------------------------------------------------------------------");
                sb.AppendLine($"1. SUCCESSFUL DATABASE INSERTS ({createdEntries.Count}):");
                sb.AppendLine("-------------------------------------------------------------------------------------------");
                if (createdEntries.Count == 0)
                {
                    sb.AppendLine("(None)");
                }
                else
                {
                    foreach (var entry in createdEntries)
                    {
                        sb.AppendLine($"[Row {entry.Row,3}] ID: {entry.Id} | Code: {entry.Code,-8} | Name: {entry.Name,-20} | Email: {entry.Email,-28} | Dept: {entry.Department,-20} | Role: {entry.Role,-15} | Status: {entry.Status}");
                    }
                }
                sb.AppendLine();

                sb.AppendLine("-------------------------------------------------------------------------------------------");
                sb.AppendLine($"2. FAILED / REJECTED ROWS ({errors.Count}):");
                sb.AppendLine("-------------------------------------------------------------------------------------------");
                if (errors.Count == 0)
                {
                    sb.AppendLine("(None)");
                }
                else
                {
                    foreach (var err in errors)
                    {
                        sb.AppendLine($"[Row {err.Row,3}] Code: {err.EmployeeCode ?? "N/A",-8} | Error: {err.Message}");
                    }
                }
                sb.AppendLine();
                sb.AppendLine("===========================================================================================");
                sb.AppendLine("END OF BULK UPLOAD AUDIT LOG");
                sb.AppendLine("===========================================================================================");

                var logContent = sb.ToString();
                var logFileName = $"bulk-upload-{timestamp}.log";

                var targetDirs = new List<string>
                {
                    Path.Combine(AppContext.BaseDirectory, "Log", "BulkUpload"),
                    Path.Combine(Directory.GetCurrentDirectory(), "Log", "BulkUpload"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "logs", "bulk_upload"),
                    Path.Combine(Directory.GetCurrentDirectory(), "logs", "bulk_upload")
                };

                foreach (var dir in targetDirs.Distinct())
                {
                    try
                    {
                        var fullDir = Path.GetFullPath(dir);
                        Directory.CreateDirectory(fullDir);
                        var filePath = Path.Combine(fullDir, logFileName);
                        File.WriteAllText(filePath, logContent);

                        if (errors.Count > 0)
                        {
                            var errorFilePath = Path.Combine(fullDir, "latest_upload_errors.log");
                            File.WriteAllText(errorFilePath, logContent);
                        }
                    }
                    catch
                    {
                        // Ignore directory resolution issues for candidate paths
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARNING] Failed to write bulk upload audit log: {ex.Message}");
            }
        }

        private static void WriteFatalErrorLog(string? originalFileName, string errorMessage)
        {
            try
            {
                var nowUtc = DateTime.UtcNow;
                var timestamp = nowUtc.ToString("yyyyMMdd-HHmmss");
                var sb = new StringBuilder();

                sb.AppendLine("===========================================================================================");
                sb.AppendLine("TRACKERPRO BULK UPLOAD FAILURE / ERROR LOG");
                sb.AppendLine($"Timestamp (UTC)   : {nowUtc:yyyy-MM-dd HH:mm:ss} UTC");
                sb.AppendLine($"Timestamp (Local) : {nowUtc.ToLocalTime():dd-MM-yyyy HH:mm:ss}");
                sb.AppendLine($"Source File       : {originalFileName ?? "Unknown"}");
                sb.AppendLine("===========================================================================================");
                sb.AppendLine();
                sb.AppendLine("FATAL UPLOAD ERROR:");
                sb.AppendLine(errorMessage);
                sb.AppendLine();
                sb.AppendLine("===========================================================================================");
                sb.AppendLine("END OF BULK UPLOAD ERROR LOG");
                sb.AppendLine("===========================================================================================");

                var logContent = sb.ToString();
                var logFileName = $"bulk-upload-error-{timestamp}.log";

                var targetDirs = new List<string>
                {
                    Path.Combine(AppContext.BaseDirectory, "Log", "BulkUpload"),
                    Path.Combine(Directory.GetCurrentDirectory(), "Log", "BulkUpload"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "logs", "bulk_upload"),
                    Path.Combine(Directory.GetCurrentDirectory(), "logs", "bulk_upload")
                };

                foreach (var dir in targetDirs.Distinct())
                {
                    try
                    {
                        var fullDir = Path.GetFullPath(dir);
                        Directory.CreateDirectory(fullDir);
                        File.WriteAllText(Path.Combine(fullDir, logFileName), logContent);
                        File.WriteAllText(Path.Combine(fullDir, "latest_upload_errors.log"), logContent);
                    }
                    catch
                    {
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARNING] Failed to write fatal upload error log: {ex.Message}");
            }
        }

    private sealed record BulkCreatedEmployeeEntry(
        int Row,
        Guid Id,
        string Code,
        string Name,
        string Email,
        string Department,
        string Designation,
        string Role,
        string Status);

    private static Dictionary<string, int> ReadHeaders(IXLWorksheet sheet)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lastCol = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        for (var col = 1; col <= lastCol; col++)
        {
            var key = NormalizeHeader(sheet.Cell(1, col).GetString());
            if (key.Length == 0 || map.ContainsKey(key)) continue;
            map[key] = col;
        }

        // Aliases for robustness across different template versions
        if (map.TryGetValue("tkid", out var tkCol)) map.TryAdd("employeecode", tkCol);
        if (map.TryGetValue("employeeid", out var empIdCol)) map.TryAdd("employeecode", empIdCol);
        if (map.TryGetValue("phonepersonal", out var ppCol)) map.TryAdd("phone", ppCol);
        if (map.TryGetValue("mobile", out var mobCol)) map.TryAdd("phone", mobCol);
        if (map.TryGetValue("alternatecontactnumber", out var acnCol)) map.TryAdd("altphone", acnCol);
        if (map.TryGetValue("alternatephone", out var altpCol)) map.TryAdd("altphone", altpCol);
        if (map.TryGetValue("altphone", out var altCol)) map.TryAdd("altphone", altCol);
        if (map.TryGetValue("currentaddressrailwaystation", out var carsCol)) map.TryAdd("address", carsCol);
        if (map.TryGetValue("currentaddresscity", out var cacCol)) map.TryAdd("address", cacCol);
        if (map.TryGetValue("currentaddress", out var caCol)) map.TryAdd("address", caCol);
        if (map.TryGetValue("address", out var addrCol)) map.TryAdd("address", addrCol);
        if (map.TryGetValue("city", out var cityCol)) map.TryAdd("address", cityCol);
        if (map.TryGetValue("emergencycontactnumber", out var ecnCol)) map.TryAdd("emergencycontact", ecnCol);
        if (map.TryGetValue("emergencycontactphone", out var ecpCol)) map.TryAdd("emergencycontact", ecpCol);
        if (map.TryGetValue("emergencyphone", out var epCol)) map.TryAdd("emergencycontact", epCol);
        if (map.TryGetValue("relationwithemergencycontact", out var rweCol)) map.TryAdd("emergencycontactrelation", rweCol);
        if (map.TryGetValue("emergencyrelation", out var erCol)) map.TryAdd("emergencycontactrelation", erCol);
        if (map.TryGetValue("subdepartment", out var subCol)) map.TryAdd("subdepartment", subCol);
        if (map.TryGetValue("subdept", out var subCol2)) map.TryAdd("subdepartment", subCol2);
        if (map.TryGetValue("subdepartmentname", out var subCol3)) map.TryAdd("subdepartment", subCol3);
        if (map.TryGetValue("onfloorrole", out var onFloorCol)) map.TryAdd("role", onFloorCol);
        if (map.TryGetValue("reportingmanagercode", out var rmcCol)) map.TryAdd("reportingmanagercode", rmcCol);
        if (map.TryGetValue("reportingmanagertkid", out var mgrTkCol)) map.TryAdd("reportingmanagercode", mgrTkCol);
        if (map.TryGetValue("reportingmanagerid", out var mgrEmpIdCol)) map.TryAdd("reportingmanagercode", mgrEmpIdCol);
        if (map.TryGetValue("reportingmanager", out var mgrCol)) map.TryAdd("reportingmanagercode", mgrCol);
        if (map.TryGetValue("locationonsite", out var locOnsiteCol)) map.TryAdd("projectsite", locOnsiteCol);
        if (map.TryGetValue("onsitelocation", out var onsiteCol)) map.TryAdd("projectsite", onsiteCol);
        if (map.TryGetValue("location", out var locCol)) map.TryAdd("projectsite", locCol);
        if (map.TryGetValue("dateofjoining", out var dojCol)) map.TryAdd("joiningdate", dojCol);
        if (map.TryGetValue("employeestatus", out var empStatusCol)) map.TryAdd("status", empStatusCol);
        if (map.TryGetValue("workertype", out var wtCol)) map.TryAdd("workertype", wtCol);
        if (map.TryGetValue("bondduration", out var bdCol)) map.TryAdd("bonddurationmonths", bdCol);
        if (map.TryGetValue("bonddurationmonths", out var bdmCol)) map.TryAdd("bonddurationmonths", bdmCol);
        if (map.TryGetValue("highestqualification", out var hqCol)) map.TryAdd("graddegree", hqCol);
        if (map.TryGetValue("graduationdegreename", out var gdnCol)) map.TryAdd("graddegree", gdnCol);
        if (map.TryGetValue("graduationdegree", out var gdCol)) map.TryAdd("graddegree", gdCol);
        if (map.TryGetValue("graduationpassingyear", out var gpyCol)) map.TryAdd("gradyear", gpyCol);
        if (map.TryGetValue("graduationyear", out var gyCol)) map.TryAdd("gradyear", gyCol);
        if (map.TryGetValue("postgraduationdegreename", out var pgdnCol)) map.TryAdd("postgraddegree", pgdnCol);
        if (map.TryGetValue("postgraduationdegree", out var pgdCol)) map.TryAdd("postgraddegree", pgdCol);
        if (map.TryGetValue("postgraduationpassingyear", out var pgpyCol)) map.TryAdd("postgradyear", pgpyCol);
        if (map.TryGetValue("postgraduationyear", out var pgyCol)) map.TryAdd("postgradyear", pgyCol);
        if (map.TryGetValue("expfresher", out var efCol)) map.TryAdd("exptype", efCol);
        if (map.TryGetValue("experiencetype", out var etCol)) map.TryAdd("exptype", etCol);
        if (map.TryGetValue("priortotalexpyears", out var teyCol)) map.TryAdd("priortotalexpyears", teyCol);
        if (map.TryGetValue("totalexpyears", out var teyCol2)) map.TryAdd("priortotalexpyears", teyCol2);
        if (map.TryGetValue("totalexperienceyears", out var teyCol3)) map.TryAdd("priortotalexpyears", teyCol3);
        if (map.TryGetValue("priortotalexpmonths", out var temCol)) map.TryAdd("priortotalexpmonths", temCol);
        if (map.TryGetValue("totalexpmonths", out var temCol2)) map.TryAdd("priortotalexpmonths", temCol2);
        if (map.TryGetValue("totalexperiencemonths", out var temCol3)) map.TryAdd("priortotalexpmonths", temCol3);
        if (map.TryGetValue("priorrelevantexpyears", out var reyCol)) map.TryAdd("priorrelevantexpyears", reyCol);
        if (map.TryGetValue("relevantexpyears", out var reyCol2)) map.TryAdd("priorrelevantexpyears", reyCol2);
        if (map.TryGetValue("relevantexperienceyears", out var reyCol3)) map.TryAdd("priorrelevantexpyears", reyCol3);
        if (map.TryGetValue("priorrelevantexpmonths", out var remCol)) map.TryAdd("priorrelevantexpmonths", remCol);
        if (map.TryGetValue("relevantexpmonths", out var remCol2)) map.TryAdd("priorrelevantexpmonths", remCol2);
        if (map.TryGetValue("relevantexperiencemonths", out var remCol3)) map.TryAdd("priorrelevantexpmonths", remCol3);
        if (map.TryGetValue("certificationdetails", out var cdCol)) map.TryAdd("certifications", cdCol);
        if (map.TryGetValue("certification", out var certCol)) map.TryAdd("certifications", certCol);
        if (map.TryGetValue("assetid", out var assetCol)) map.TryAdd("assetid", assetCol);

        return map;
    }

    private static Dictionary<string, string> ReadRow(IXLRow row, Dictionary<string, int> headerMap)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, col) in headerMap)
            values[key] = ReadCell(row.Cell(col));
        return values;
    }

    internal static void ValidateEducationYears(
        string? gradDegree,
        string? gradYear,
        string? postGradDegree,
        string? postGradYear,
        Action<string?, string> addErr)
    {
        var currentYear = DateTime.UtcNow.Year;

        void ValidatePair(
            string? degree,
            string? year,
            string degreeField,
            string yearField,
            string missingDegreeMessage,
            string missingYearMessage,
            string rangePrefix)
        {
            var hasDegree = !string.IsNullOrWhiteSpace(degree)
                && !degree.Equals("NA", StringComparison.OrdinalIgnoreCase);
            var hasYear = !string.IsNullOrWhiteSpace(year)
                && !year.Equals("NA", StringComparison.OrdinalIgnoreCase);

            if (hasYear && !hasDegree)
                addErr(degreeField, missingDegreeMessage);
            if (hasDegree && !hasYear)
                addErr(yearField, missingYearMessage);
            if (hasYear)
            {
                if (!int.TryParse(year!.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    || parsed < 1950 || parsed > currentYear)
                {
                    addErr(yearField, $"{rangePrefix} must be between 1950 and {currentYear}.");
                }
            }
        }

        ValidatePair(
            gradDegree,
            gradYear,
            "Graduation Degree Name",
            "Graduation - Passing Year",
            "Graduation degree name is required when graduation passing year is selected.",
            "Graduation passing year is required when graduation degree is selected.",
            "Graduation year");

        ValidatePair(
            postGradDegree,
            postGradYear,
            "Post Graduation Degree Name",
            "Post Graduation - Passing Year",
            "Post graduation degree name is required when post graduation passing year is selected.",
            "Post graduation passing year is required when post graduation degree is selected.",
            "Post graduation year");

        if (!GraduationYearRules.IsPostGradYearAfterGradYear(gradYear, postGradYear))
        {
            addErr("Post Graduation - Passing Year", GraduationYearRules.PostGradMessage + ".");
        }
    }

    private static string ReadCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return "";
        if (cell.DataType == XLDataType.DateTime)
            return cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (cell.DataType == XLDataType.Number)
        {
            var fmtId = cell.Style.NumberFormat.NumberFormatId;
            var fmt = cell.Style.NumberFormat.Format ?? string.Empty;
            var isDateFormat = (fmtId >= 14 && fmtId <= 22)
                || (fmt.Contains('y', StringComparison.OrdinalIgnoreCase)
                    && (fmt.Contains('m', StringComparison.OrdinalIgnoreCase)
                        || fmt.Contains('d', StringComparison.OrdinalIgnoreCase)));
            if (isDateFormat && cell.TryGetValue(out DateTime dateTime) && dateTime.Year > 1900)
                return dateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return cell.GetDouble().ToString("0", CultureInfo.InvariantCulture);
        }

        return cell.GetString().Trim();
    }

    private static string NormalizeHeader(string raw)
    {
        var chars = raw.Trim().ToLowerInvariant()
            .Replace("pf/uan", "uan", StringComparison.Ordinal)
            .Replace("pf uan", "uan", StringComparison.Ordinal)
            .Where(c => char.IsAsciiLetterOrDigit(c))
            .ToArray();
        return new string(chars);
    }

    private static string GetValue(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value.Trim() : "";

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static bool IsNoManagerPlaceholder(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var trimmed = value.Trim();
        return trimmed.Equals("Not Required", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("NA", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("N/A", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("None", StringComparison.OrdinalIgnoreCase);
    }

    private static DateOnly? ParseDate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = raw.Trim();
        // Day-first matches the sample and the web app. Year-first is what Excel date
        // cells are normalized to in ReadCell, so older files still upload.
        string[] formats = ["dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd"];
        if (DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;
        return null;
    }

    private static List<string>? SplitList(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var items = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        return items.Count == 0 ? null : items;
    }
}
