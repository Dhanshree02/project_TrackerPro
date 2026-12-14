using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.Resources.DTOs;
using PMS.API.Modules.Resources.Models;
using PMS.API.Shared.Common.Wrappers;

namespace PMS.IntegrationTests;

public class ResourceModuleTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly WebApplicationFactory<Program> _factory;

    public ResourceModuleTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
        factory = factory.WithWebHostBuilder(b =>
            b.UseSetting("Database:AutoMigrate", "false"));
        _client = factory.CreateClient();
    }

    private Task<string> LoginAsync()
    {
        _client.DefaultRequestHeaders.Remove("X-User-Email");
        _client.DefaultRequestHeaders.Add("X-User-Email", "dhanshree@acme.co");
        return Task.FromResult("dev-bypass-token");
    }

    [Fact]
    public async Task EmployeeCrud_And_Offboard_RoundTrip()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var code = "TK-" + Random.Shared.Next(2000, 9999);
        var create = new CreateEmployeeRequest(
            EmployeeCode: code,
            FirstName: "Integration",
            LastName: "Resource",
            WorkEmail: $"integration.resource.{Guid.NewGuid():N}@acme.co",
            PersonalEmail: null,
            Phone: null,
            AltPhone: null,
            Gender: null,
            DateOfBirth: null,
            Address: null,
            EmergencyContact: null,
            MaritalStatus: null,
            Nationality: null,
            NationalityId: null,
            DepartmentId: null,
            DesignationId: null,
            Role: "Employee",
            JobRoleId: null,
            ReportingManagerId: null,
            BusinessUnit: null,
            WorkLocation: null,
            OfficeBranch: null,
            Category: null,
            Team: null,
            JoiningDate: null,
            Status: "Active",
            ConfirmationStatus: null,
            ProbationStatus: null,
            Experience: null,
            PreviousCompany: null,
            EmploymentType: null,
            ContractType: null,
            BondStatus: null,
            NoticePeriod: null,
            ProjectSite: null,
            AssetId: null,
            ExitType: null,
            ExitReason: null,
            Education: null,
            Skills: ["C#"],
            Certifications: null,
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
            ComplianceStatus: null);

        var createResponse = await _client.PostAsJsonAsync("/api/v1/employees", create);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<EmployeeDetailDto>>();
        Assert.NotNull(created?.Data);
        var id = created!.Data!.Id;

        var getResponse = await _client.GetAsync($"/api/v1/employees/{id}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        var updateResponse = await _client.PutAsJsonAsync($"/api/v1/employees/{id}",
            new UpdateEmployeeRequest(
                FirstName: null,
                LastName: null,
                WorkEmail: null,
                PersonalEmail: null,
                Phone: null,
                AltPhone: null,
                Gender: null,
                DateOfBirth: null,
                Address: null,
                EmergencyContact: null,
                MaritalStatus: null,
                Nationality: null,
                NationalityId: null,
                DepartmentId: null,
                DesignationId: null,
                Department: null,
                Designation: null,
                Role: null,
                JobRoleId: null,
                ReportingManagerId: null,
                BusinessUnit: null,
                WorkLocation: null,
                OfficeBranch: null,
                Category: "Permanent - Without Bond",
                Team: null,
                JoiningDate: null,
                Status: "Probation",
                ConfirmationStatus: null,
                ProbationStatus: null,
                Experience: null,
                PreviousCompany: null,
                EmploymentType: null,
                ContractType: null,
                BondStatus: null,
                NoticePeriod: null,
                ProjectSite: null,
                AssetId: null,
                ExitType: null,
                ExitReason: null,
                Education: null,
                Skills: null,
                Certifications: null,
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
                ComplianceStatus: null));
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var offboardResponse = await _client.PostAsJsonAsync($"/api/v1/employees/{id}/offboard",
            new OffboardEmployeeRequest(
                ResignationDate: DateOnly.FromDateTime(DateTime.UtcNow),
                LastWorkingDay: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                ReasonForLeaving: "Integration test",
                NoticePeriodServed: "30 days",
                ExitChecklistJson: "{}",
                AssetReturnJson: "{}",
                FinalSettlementJson: "{}",
                ExitType: "Resign",
                ExitReason: "Integration test"));
        Assert.Equal(HttpStatusCode.OK, offboardResponse.StatusCode);

        var duringNotice = await _client.GetAsync($"/api/v1/employees/{id}");
        Assert.Equal(HttpStatusCode.OK, duringNotice.StatusCode);

        var pastCode = "TK-" + Random.Shared.Next(2000, 9999);
        var pastCreate = create with
        {
            EmployeeCode = pastCode,
            WorkEmail = $"integration.resource.{Guid.NewGuid():N}@acme.co",
        };
        var pastCreateResponse = await _client.PostAsJsonAsync("/api/v1/employees", pastCreate);
        Assert.Equal(HttpStatusCode.Created, pastCreateResponse.StatusCode);
        var pastCreated = await pastCreateResponse.Content.ReadFromJsonAsync<ApiResponse<EmployeeDetailDto>>();
        var pastId = pastCreated!.Data!.Id;

        var pastOffboard = await _client.PostAsJsonAsync($"/api/v1/employees/{pastId}/offboard",
            new OffboardEmployeeRequest(
                ResignationDate: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)),
                LastWorkingDay: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
                ReasonForLeaving: "Notice already ended",
                NoticePeriodServed: "30 days",
                ExitChecklistJson: "{}",
                AssetReturnJson: "{}",
                FinalSettlementJson: "{}",
                ExitType: "Resign",
                ExitReason: "Notice already ended"));
        Assert.Equal(HttpStatusCode.OK, pastOffboard.StatusCode);

        var afterNotice = await _client.GetAsync($"/api/v1/employees/{pastId}");
        Assert.Equal(HttpStatusCode.NotFound, afterNotice.StatusCode);
    }

    [Fact]
    public async Task EmployeeCatalogs_Filter_And_Create()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var nationalities = await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            "/api/v1/employees/meta/nationalities");
        Assert.NotNull(nationalities?.Data);
        Assert.Contains(nationalities.Data, n => n.Name == "Indian");

        var salaryBands = await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            "/api/v1/employees/meta/salary-bands");
        Assert.NotNull(salaryBands?.Data);
        Assert.Equal(5, salaryBands.Data.Count);
        Assert.Contains(salaryBands.Data, b => b.Name == "L1");

        var departments = await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            "/api/v1/employees/meta/departments");
        Assert.NotNull(departments?.Data);
        var engineering = Assert.Single(departments.Data, d => d.Code == "engineering");

        var designations = await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            $"/api/v1/employees/meta/designations?departmentId={engineering.Id}");
        Assert.NotNull(designations?.Data);
        Assert.NotEmpty(designations.Data);
        Assert.All(designations.Data, d => Assert.Equal(engineering.Id, d.ParentId));

        var softwareEngineer = Assert.Single(designations.Data, d => d.Code == "software_engineer");
        var roles = await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            $"/api/v1/employees/meta/roles?designationId={softwareEngineer.Id}");
        Assert.NotNull(roles?.Data);
        Assert.NotEmpty(roles.Data);
        Assert.All(roles.Data, r => Assert.Equal(softwareEngineer.Id, r.ParentId));

        var deptResponse = await _client.PostAsJsonAsync("/api/v1/employees/meta/departments",
            new CreateCatalogItemRequest("Engineering"));
        Assert.Equal(HttpStatusCode.OK, deptResponse.StatusCode);
        var dept = (await deptResponse.Content.ReadFromJsonAsync<ApiResponse<MetaOptionDto>>())!.Data!;
        Assert.Equal(engineering.Id, dept.Id);

        var desigResponse = await _client.PostAsJsonAsync("/api/v1/employees/meta/designations",
            new CreateCatalogItemRequest("Software Engineer", engineering.Id));
        Assert.Equal(HttpStatusCode.OK, desigResponse.StatusCode);
        var desig = (await desigResponse.Content.ReadFromJsonAsync<ApiResponse<MetaOptionDto>>())!.Data!;
        Assert.Equal(softwareEngineer.Id, desig.Id);

        var roleResponse = await _client.PostAsJsonAsync("/api/v1/employees/meta/roles",
            new CreateCatalogItemRequest("Developer", softwareEngineer.Id));
        Assert.Equal(HttpStatusCode.OK, roleResponse.StatusCode);
        var role = (await roleResponse.Content.ReadFromJsonAsync<ApiResponse<MetaOptionDto>>())!.Data!;
        Assert.Equal(softwareEngineer.Id, role.ParentId);

        var tooYoung = new CreateEmployeeRequest(
            EmployeeCode: "TK-" + Random.Shared.Next(2000, 9999),
            FirstName: "TooYoung",
            LastName: "Person",
            WorkEmail: $"too.young.{Guid.NewGuid():N}@acme.co",
            PersonalEmail: null,
            Phone: null,
            AltPhone: null,
            Gender: null,
            DateOfBirth: DateOnly.FromDateTime(DateTime.UtcNow.Date.AddYears(-10)),
            Address: null,
            EmergencyContact: null,
            MaritalStatus: null,
            Nationality: null,
            NationalityId: null,
            DepartmentId: null,
            DesignationId: null,
            Role: null,
            JobRoleId: null,
            ReportingManagerId: null,
            BusinessUnit: null,
            WorkLocation: null,
            OfficeBranch: null,
            Category: null,
            Team: null,
            JoiningDate: null,
            Status: "Active",
            ConfirmationStatus: null,
            ProbationStatus: null,
            Experience: null,
            PreviousCompany: null,
            EmploymentType: null,
            ContractType: null,
            BondStatus: null,
            NoticePeriod: null,
            ProjectSite: null,
            AssetId: null,
            ExitType: null,
            ExitReason: null,
            Education: null,
            Skills: null,
            Certifications: null,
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
            ComplianceStatus: null);
        var youngResponse = await _client.PostAsJsonAsync("/api/v1/employees", tooYoung);
        Assert.Equal(HttpStatusCode.BadRequest, youngResponse.StatusCode);
    }

    [Theory]
    [InlineData("sahil@")]
    [InlineData("@gmail.com")]
    [InlineData("sahil@gmail")]
    [InlineData("sahil gmail.com")]
    [InlineData("sahil@.com")]
    [InlineData("sahil#test@gmail.com")]
    [InlineData("sahil$test@gmail.com")]
    [InlineData("sahil%test@gmail.com")]
    [InlineData("sahil^test@gmail.com")]
    [InlineData("sahil+tag@gmail.com")]
    public async Task CreateEmployee_RejectsInvalidWorkEmail(string workEmail)
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var response = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Sahil",
            lastName = "Lad",
            workEmail,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("valid email", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"data\":{", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateEmployee_PersistsOnboardProfileFields()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var departments = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            "/api/v1/employees/meta/departments"))!.Data!;
        var engineering = Assert.Single(departments, d => d.Code == "engineering");
        var designations = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            $"/api/v1/employees/meta/designations?departmentId={engineering.Id}"))!.Data!;
        var softwareEngineer = Assert.Single(designations, d => d.Code == "software_engineer");
        var roles = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            $"/api/v1/employees/meta/roles?designationId={softwareEngineer.Id}"))!.Data!;
        var jobRole = Assert.Single(roles, r => r.Name == "Developer");
        var nationalities = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            "/api/v1/catalogs/nationalities"))!.Data!;
        var indian = Assert.Single(nationalities, n => n.Name == "Indian");
        var salaryBands = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            "/api/v1/employees/meta/salary-bands"))!.Data!;
        var l2 = Assert.Single(salaryBands, b => b.Name == "L2");

        var code = "TK-" + Random.Shared.Next(2000, 9999);
        var payload = new
        {
            employeeCode = code,
            firstName = "Priya",
            lastName = "Shah",
            workEmail = $"priya.shah.{Guid.NewGuid():N}@acme.co",
            gender = "Female",
            dateOfBirth = "1994-03-12",
            address = "Andheri East, Mumbai",
            emergencyContact = "9876543210",
            maritalStatus = "Married",
            nationalityId = indian.Id,
            departmentId = engineering.Id,
            designationId = softwareEngineer.Id,
            jobRoleId = jobRole.Id,
            businessUnit = "Enterprise",
            team = "Platform",
            workLocation = "Mumbai",
            officeBranch = "HQ Tower",
            projectSite = "Offsite",
            probationStatus = "6 months",
            probationPeriod = "6 months",
            experience = "5 years",
            previousCompany = "Acme",
            employmentType = "Full-time",
            contractType = "Permanent",
            bondStatus = "No",
            salaryBandId = l2.Id,
            assetId = "TK-4029",
            education = "B.Tech",
            skills = new[] { "React", "Mentoring" },
            certifications = new[] { "AWS" },
            languages = new[] { "English", "Hindi" },
            status = "Active",
        };

        var createResponse = await _client.PostAsJsonAsync("/api/v1/employees", payload);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<EmployeeDetailDto>>();
        Assert.NotNull(created?.Data);
        var emp = created!.Data!;

        Assert.Equal("Female", emp.Gender);
        Assert.Equal(new DateOnly(1994, 3, 12), emp.DateOfBirth);
        Assert.Equal("Andheri East, Mumbai", emp.Address);
        Assert.Equal("9876543210", emp.EmergencyContact);
        Assert.Equal("Married", emp.MaritalStatus);
        Assert.Equal("Indian", emp.Nationality);
        Assert.Equal(engineering.Name, emp.Department);
        Assert.Equal(softwareEngineer.Name, emp.Designation);
        Assert.Equal("Enterprise", emp.BusinessUnit);
        Assert.Equal("Mumbai", emp.WorkLocation);
        Assert.Equal("HQ Tower", emp.OfficeBranch);
        Assert.Equal("Platform", emp.Team);
        Assert.Equal("6 months", emp.ProbationStatus);
        Assert.Equal("5 years", emp.Experience);
        Assert.Equal("Acme", emp.PreviousCompany);
        Assert.Equal("Full-time", emp.EmploymentType);
        Assert.Equal("Permanent", emp.ContractType);
        Assert.Equal("No", emp.BondStatus);
        Assert.Equal("L2", emp.SalaryBand);
        Assert.Equal("TK-4029", emp.AssetId);
        Assert.Equal("B.Tech", emp.Education);
        Assert.Equal(new[] { "React", "Mentoring" }, emp.Skills.ToArray());
        Assert.Equal(new[] { "AWS" }, emp.Certifications.ToArray());
        Assert.Equal(new[] { "English", "Hindi" }, emp.Languages.ToArray());
    }

    [Fact]
    public async Task CreateEmployee_RejectsPastJoiningDate()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var pastJoin = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-2));
        var payload = new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Past",
            lastName = "Joiner",
            workEmail = $"past.join.{Guid.NewGuid():N}@acme.co",
            joiningDate = pastJoin.ToString("yyyy-MM-dd"),
            status = "Active",
        };

        var response = await _client.PostAsJsonAsync("/api/v1/employees", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateEmployee_RejectsDuplicateWorkEmailAndPhone()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var workEmail = $"dup.identity.{suffix}@acme.co";
        var phone = "9" + Random.Shared.Next(100000000, 999999999).ToString();
        var aadhaar = "2" + Random.Shared.Next(100000000, 999999999).ToString() + Random.Shared.Next(10, 99).ToString();
        var uan = "1" + Random.Shared.Next(100000000, 999999999).ToString() + Random.Shared.Next(10, 99).ToString();

        var first = new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Dup",
            lastName = "One",
            workEmail,
            phone,
            pan = $"BBBBB{Random.Shared.Next(1000, 9999)}B",
            aadhaar,
            pfUan = uan,
        };
        var firstResponse = await _client.PostAsJsonAsync("/api/v1/employees", first);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        var dupEmail = new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Dup",
            lastName = "Two",
            workEmail,
            phone = "8" + phone[1..],
        };
        var emailResponse = await _client.PostAsJsonAsync("/api/v1/employees", dupEmail);
        Assert.Equal(HttpStatusCode.Conflict, emailResponse.StatusCode);
        var emailJson = await emailResponse.Content.ReadAsStringAsync();
        Assert.Contains("work email", emailJson, StringComparison.OrdinalIgnoreCase);

        var dupPhone = new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Dup",
            lastName = "Three",
            workEmail = $"dup.phone.{suffix}@acme.co",
            phone,
        };
        var phoneResponse = await _client.PostAsJsonAsync("/api/v1/employees", dupPhone);
        Assert.Equal(HttpStatusCode.Conflict, phoneResponse.StatusCode);
        var phoneJson = await phoneResponse.Content.ReadAsStringAsync();
        Assert.Contains("phone", phoneJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateAndUpdateEmployee_RejectsEmergencyContactMatchingPhone()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var phone = "9" + Random.Shared.Next(100000000, 999999999).ToString();

        var sameOnCreate = new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Same",
            lastName = "Phone",
            workEmail = $"same.phone.{suffix}@acme.co",
            phone,
            emergencyContact = phone,
        };
        var createResp = await _client.PostAsJsonAsync("/api/v1/employees", sameOnCreate);
        Assert.Equal(HttpStatusCode.BadRequest, createResp.StatusCode);
        var createJson = await createResp.Content.ReadAsStringAsync();
        Assert.Contains("different", createJson, StringComparison.OrdinalIgnoreCase);

        var code = "TK-" + Random.Shared.Next(2000, 9999);
        var validCreate = new
        {
            employeeCode = code,
            firstName = "Diff",
            lastName = "Phone",
            workEmail = $"diff.phone.{suffix}@acme.co",
            phone,
            emergencyContact = "8" + phone[1..],
        };
        var okCreate = await _client.PostAsJsonAsync("/api/v1/employees", validCreate);
        Assert.Equal(HttpStatusCode.Created, okCreate.StatusCode);

        var sameOnUpdate = await _client.PutAsJsonAsync($"/api/v1/employees/{code}", new
        {
            emergencyContact = phone,
        });
        Assert.Equal(HttpStatusCode.Conflict, sameOnUpdate.StatusCode);
        var updateJson = await sameOnUpdate.Content.ReadAsStringAsync();
        Assert.Contains("different", updateJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateAndUpdateEmployee_RejectsPostGradYearNotGreaterThanGradYear()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var sameYearCreate = new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Grad",
            lastName = "SameYear",
            workEmail = $"grad.same.{suffix}@acme.co",
            gradDegree = "B.A.",
            gradYear = "2021",
            postGradDegree = "M.A.",
            postGradYear = "2021",
        };
        var sameResp = await _client.PostAsJsonAsync("/api/v1/employees", sameYearCreate);
        Assert.Equal(HttpStatusCode.BadRequest, sameResp.StatusCode);
        var sameJson = await sameResp.Content.ReadAsStringAsync();
        Assert.Contains("greater than graduation passing year", sameJson, StringComparison.OrdinalIgnoreCase);

        var code = "TK-" + Random.Shared.Next(2000, 9999);
        var validCreate = new
        {
            employeeCode = code,
            firstName = "Grad",
            lastName = "Valid",
            workEmail = $"grad.valid.{suffix}@acme.co",
            gradDegree = "B.A.",
            gradYear = "2021",
            postGradDegree = "M.A.",
            postGradYear = "2023",
        };
        var okResp = await _client.PostAsJsonAsync("/api/v1/employees", validCreate);
        Assert.Equal(HttpStatusCode.Created, okResp.StatusCode);

        var sameOnUpdate = await _client.PutAsJsonAsync($"/api/v1/employees/{code}", new
        {
            postGradYear = "2021",
        });
        Assert.Equal(HttpStatusCode.BadRequest, sameOnUpdate.StatusCode);
        var updateJson = await sameOnUpdate.Content.ReadAsStringAsync();
        Assert.Contains("greater than graduation passing year", updateJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReportingManagerHierarchy_FiltersAndValidatesByDepartmentDesignationAndSubDepartment()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var rulesResp = await _client.GetFromJsonAsync<ApiResponse<List<ReportingHierarchyRuleDto>>>(
            "/api/v1/employees/meta/reporting-hierarchy");
        Assert.NotNull(rulesResp?.Data);
        Assert.Contains(rulesResp!.Data!, r => r.RoleKey == "Manager" && r.AllowedManagerRoles.Contains("Sr. Manager"));
        Assert.Contains(rulesResp.Data!, r => r.RoleKey == "Leader" && !r.RequiresReportingManager);

        var departments = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            "/api/v1/employees/meta/departments"))!.Data!;
        var coreDept = departments.First(d => d.Name == "Core");
        var opsDept = departments.First(d => d.Name == "Services - Operations");

        var coreDesigs = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            $"/api/v1/employees/meta/designations?departmentId={coreDept.Id}"))!.Data!;
        var cooDesig = coreDesigs.First(d => d.Name.Contains("Chief Operating Officer", StringComparison.OrdinalIgnoreCase));

        var opsDesigs = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
            $"/api/v1/employees/meta/designations?departmentId={opsDept.Id}"))!.Data!;
        var socLead1 = opsDesigs.First(d => d.Name == "SOC Lead - I");
        var socLead2 = opsDesigs.First(d => d.Name == "SOC Lead - II");
        var principalMgr = opsDesigs.First(d => d.Name == "Principal Manager - I");
        var socAnalyst = opsDesigs.First(d => d.Name == "SOC Analyst - I");

        var coreElig = (await _client.GetFromJsonAsync<ApiResponse<ReportingManagerEligibilityDto>>(
            $"/api/v1/employees/meta/reporting-managers/eligibility?departmentId={coreDept.Id}&designationId={cooDesig.Id}"))!.Data!;
        Assert.False(coreElig.RequiresReportingManager);
        Assert.Empty(coreElig.Managers);

        var hrDept = departments.FirstOrDefault(d => d.Name == "Functional - HR");
        if (hrDept is not null)
        {
            var hrDesigs = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
                $"/api/v1/employees/meta/designations?departmentId={hrDept.Id}"))!.Data!;
            var hrIntern = hrDesigs.FirstOrDefault(d => d.Name == "Intern");
            if (hrIntern is not null)
            {
                var hrInternElig = (await _client.GetFromJsonAsync<ApiResponse<ReportingManagerEligibilityDto>>(
                    $"/api/v1/employees/meta/reporting-managers/eligibility?departmentId={hrDept.Id}&designationId={hrIntern.Id}"))!.Data!;
                Assert.True(hrInternElig.RequiresReportingManager);
                Assert.NotEmpty(hrInternElig.Managers);
                Assert.DoesNotContain(hrInternElig.Managers, m => string.Equals(m.DefaultRoleName, "Leader", StringComparison.OrdinalIgnoreCase));
            }
        }

        var mgrElig = (await _client.GetFromJsonAsync<ApiResponse<ReportingManagerEligibilityDto>>(
            $"/api/v1/employees/meta/reporting-managers/eligibility?departmentId={opsDept.Id}&designationId={socLead1.Id}"))!.Data!;
        Assert.True(mgrElig.RequiresReportingManager);
        Assert.Contains("Sr. Manager", mgrElig.AllowedManagerRoles);

        var srMgrElig = (await _client.GetFromJsonAsync<ApiResponse<ReportingManagerEligibilityDto>>(
            $"/api/v1/employees/meta/reporting-managers/eligibility?departmentId={opsDept.Id}&designationId={socLead2.Id}"))!.Data!;
        Assert.True(srMgrElig.RequiresReportingManager);
        Assert.Contains("Head Of Department", srMgrElig.AllowedManagerRoles);

        var hodElig = (await _client.GetFromJsonAsync<ApiResponse<ReportingManagerEligibilityDto>>(
            $"/api/v1/employees/meta/reporting-managers/eligibility?departmentId={opsDept.Id}&designationId={principalMgr.Id}"))!.Data!;
        Assert.True(hodElig.RequiresReportingManager);
        Assert.Contains("Leader", hodElig.AllowedManagerRoles);

        foreach (var coreReportingSpec in new (string DeptName, string DesigName)[]
        {
            ("Functional - HR", "HR Head"),
            ("Functional - Sales", "Director - Product Sales"),
            ("Functional - Project Management", "Senior PMO - II"),
            ("Functional - Project Management", "Senior Delivery Account Manager - II"),
            ("Functional - Project Management", "Delivery Account Manager - II"),
        })
        {
            var d = departments.FirstOrDefault(x => x.Name == coreReportingSpec.DeptName);
            if (d is null) continue;
            var dDesigs = (await _client.GetFromJsonAsync<ApiResponse<List<MetaOptionDto>>>(
                $"/api/v1/employees/meta/designations?departmentId={d.Id}"))!.Data!;
            var des = dDesigs.FirstOrDefault(x => x.Name == coreReportingSpec.DesigName);
            if (des is null) continue;
            var elig = (await _client.GetFromJsonAsync<ApiResponse<ReportingManagerEligibilityDto>>(
                $"/api/v1/employees/meta/reporting-managers/eligibility?departmentId={d.Id}&designationId={des.Id}"))!.Data!;
            Assert.True(elig.RequiresReportingManager);
            Assert.Equal(["Leader"], elig.AllowedManagerRoles);
        }

        // Creating an SOC Lead - I (Manager) reporting to a Team Member (invalid) should be rejected with 400.
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var invalidMgrEmp = new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Team",
            lastName = "Member",
            workEmail = $"tm.{suffix}@acme.co",
            departmentId = opsDept.Id,
            designationId = socAnalyst.Id,
        };
        var invalidMgrResp = await _client.PostAsJsonAsync("/api/v1/employees", invalidMgrEmp);
        Assert.Equal(HttpStatusCode.Created, invalidMgrResp.StatusCode);
        var invalidMgrId = (await invalidMgrResp.Content.ReadFromJsonAsync<ApiResponse<EmployeeDetailDto>>())!.Data!.Id;

        var badHierarchy = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            employeeCode = "TK-" + Random.Shared.Next(2000, 9999),
            firstName = "Soc",
            lastName = "Manager",
            workEmail = $"soc.mgr.{suffix}@acme.co",
            departmentId = opsDept.Id,
            designationId = socLead1.Id,
            reportingManagerId = invalidMgrId,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badHierarchy.StatusCode);
    }

    [Fact]
    public async Task EmployeeCode_MustBeTkFormat_And_IsEditable()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var badFormat = new
        {
            employeeCode = "EMP-" + Random.Shared.Next(2000, 9999),
            firstName = "Bad",
            lastName = "Code",
            workEmail = $"bad.code.{Guid.NewGuid():N}@acme.co",
        };
        var badResponse = await _client.PostAsJsonAsync("/api/v1/employees", badFormat);
        Assert.Equal(HttpStatusCode.BadRequest, badResponse.StatusCode);

        var internCode = "TKI-" + Random.Shared.Next(2000, 9999);
        var create = new
        {
            employeeCode = internCode.ToLowerInvariant(),
            firstName = "Intern",
            lastName = "Code",
            workEmail = $"intern.code.{Guid.NewGuid():N}@acme.co",
        };
        var createResponse = await _client.PostAsJsonAsync("/api/v1/employees", create);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<EmployeeDetailDto>>();
        Assert.Equal(internCode, created!.Data!.EmployeeCode);

        var newCode = "TK-" + Random.Shared.Next(2000, 9999);
        var rename = await _client.PutAsJsonAsync($"/api/v1/employees/{internCode}", new { employeeCode = newCode });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        var renamed = await rename.Content.ReadFromJsonAsync<ApiResponse<EmployeeDetailDto>>();
        Assert.Equal(newCode, renamed!.Data!.EmployeeCode);

        var badRename = await _client.PutAsJsonAsync($"/api/v1/employees/{newCode}", new { employeeCode = "TK-12" });
        Assert.Equal(HttpStatusCode.BadRequest, badRename.StatusCode);
    }

    [Fact]
    public async Task EmployeeBulk_SampleDownload_And_DuplicateUploadRejected()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var sample = await _client.GetAsync("/api/v1/employees/bulk/sample");
        Assert.Equal(HttpStatusCode.OK, sample.StatusCode);
        Assert.Contains("spreadsheetml.sheet", sample.Content.Headers.ContentType?.MediaType ?? "");
        var bytes = await sample.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 0);

        async Task<ApiResponse<EmployeeBulkUploadResult>> UploadAsync()
        {
            using var content = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            content.Add(file, "file", "employee-bulk-upload-sample.xlsx");
            var response = await _client.PostAsync("/api/v1/employees/bulk", content);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<ApiResponse<EmployeeBulkUploadResult>>())!;
        }

        var first = await UploadAsync();
        Assert.NotNull(first.Data);
        var second = await UploadAsync();
        Assert.NotNull(second.Data);
        Assert.Equal(0, second.Data!.Created);
        Assert.True(second.Data.Failed >= 1);
        Assert.Contains(second.Data.Errors, e =>
            e.Message.Contains("already exist", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task UpdateEmployee_OnlyReportingManagerChanged_GeneratesNotificationWithOnlyReportingManager()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var joiningDate = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-3));
        var bondExpiry = joiningDate.AddMonths(24);
        var manager1 = await db.Employees.FirstOrDefaultAsync(e => e.DeletedAtUtc == null);
        Assert.NotNull(manager1);
        var manager2 = await db.Employees.FirstOrDefaultAsync(e => e.DeletedAtUtc == null && e.Id != manager1.Id);
        Assert.NotNull(manager2);

        var code = "TK-" + Random.Shared.Next(1000, 9999).ToString("D4");
        var emp = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FirstName = "TestRohan",
            LastName = "Deshpande",
            WorkEmail = $"testrohan.{Guid.NewGuid():N}@talakunchi.com",
            ReportingManagerId = manager1.Id,
            Experience = "2 yrs 0 mos (Relevant: 2 yrs 0 mos)",
            PriorTotalExp = "2 yrs 0 mos",
            PriorRelevantExp = "2 yrs 0 mos",
            BondDelivered = "Yes",
            BondDurationMonths = 24,
            BondExpiryDate = bondExpiry,
            BondStatus = "Completed",
            JoiningDate = joiningDate,
            BillableStatus = "Billable",
            ProjectType = "Long Term",
            Category = "Permanent - Bond",
            Status = "Active",
            ConfirmationStatus = "Active",
            Role = "Employee",
            BusinessUnit = "Talakunchi Networks Private Limited",
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Employees.Add(emp);
        await db.SaveChangesAsync();

        var updateReq = new UpdateEmployeeRequest(
            EmployeeCode: emp.EmployeeCode,
            FirstName: emp.FirstName,
            LastName: emp.LastName,
            WorkEmail: emp.WorkEmail,
            ReportingManagerId: manager2.Id,
            Experience: "2 Years (Relevant: 2 Years)",
            PriorTotalExp: "2 Years",
            PriorRelevantExp: "2 Years",
            BondStatus: "Expired",
            BondExpiryDate: bondExpiry,
            BondDelivered: "Yes",
            BondDurationMonths: 24,
            BillableStatus: "Billable",
            ProjectType: "Long Term",
            Category: "Permanent - Bond",
            Status: "Active",
            ConfirmationStatus: "Active",
            Role: "Employee",
            BusinessUnit: "Talakunchi Networks Private Limited",
            JoiningDate: joiningDate
        );

        var updateRes = await _client.PutAsJsonAsync($"/api/v1/employees/{emp.Id}", updateReq);
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);

        var notif = await db.ActionNotifications
            .OrderByDescending(n => n.CreatedAtUtc)
            .FirstOrDefaultAsync(n => n.RecipientEmployeeId == manager2.Id && n.RelatedTask == emp.EmployeeCode);

        Assert.NotNull(notif);
        Assert.Contains("change their profile Reporting Manager by", notif.Title);
        Assert.DoesNotContain("Experience", notif.Title);
        Assert.DoesNotContain("Bond Status", notif.Title);
        Assert.DoesNotContain("Billable Status", notif.Title);
        Assert.DoesNotContain("Project Type", notif.Title);
        Assert.DoesNotContain("Prior Total Experience", notif.Title);
        Assert.DoesNotContain("Prior Relevant Experience", notif.Title);
        Assert.DoesNotContain("Bond Expiry Date", notif.Title);

        var log = await db.EmployeeActivityLogs
            .OrderByDescending(l => l.CreatedAtUtc)
            .FirstOrDefaultAsync(l => l.EmployeeId == emp.Id && l.Action == "Updated");

        Assert.NotNull(log);
        Assert.Equal("Updated: Reporting Manager", log.Details);
    }

    [Fact]
    public async Task UpdateEmployee_WithNullLegacyFields_EditingOnlyReportingManager_DoesNotTriggerFalsePositives()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var joiningDate = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-3));
        var manager1 = await db.Employees.FirstOrDefaultAsync(e => e.DeletedAtUtc == null);
        Assert.NotNull(manager1);
        var manager2 = await db.Employees.FirstOrDefaultAsync(e => e.DeletedAtUtc == null && e.Id != manager1.Id);
        Assert.NotNull(manager2);

        var code = "TK-" + Random.Shared.Next(1000, 9999).ToString("D4");
        var emp = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FirstName = "LegacyRohan",
            LastName = "Deshpande",
            WorkEmail = $"legacyrohan.{Guid.NewGuid():N}@talakunchi.com",
            ReportingManagerId = manager1.Id,
            Experience = "Fresher",
            PriorTotalExp = "0",
            PriorRelevantExp = "0",
            BondDelivered = "Yes",
            BondDurationMonths = 24,
            BondExpiryDate = null,
            BondStatus = null,
            JoiningDate = joiningDate,
            BillableStatus = null,
            ProjectType = null,
            Category = "Permanent - Bond",
            Status = "Active",
            ConfirmationStatus = "Active",
            Role = "Employee",
            BusinessUnit = "Talakunchi Networks Private Limited",
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Employees.Add(emp);
        await db.SaveChangesAsync();

        var updateReq = new UpdateEmployeeRequest(
            EmployeeCode: emp.EmployeeCode,
            FirstName: emp.FirstName,
            LastName: emp.LastName,
            WorkEmail: emp.WorkEmail,
            ReportingManagerId: manager2.Id,
            Experience: "Fresher",
            PriorTotalExp: "0",
            PriorRelevantExp: "0",
            BondStatus: "Expired",
            BondExpiryDate: joiningDate.AddMonths(24),
            BondDelivered: "Yes",
            BondDurationMonths: 24,
            BillableStatus: null,
            ProjectType: null,
            Category: "Permanent - Bond",
            Status: "Active",
            ConfirmationStatus: "Active",
            Role: "Employee",
            BusinessUnit: "Talakunchi Networks Private Limited",
            JoiningDate: joiningDate
        );

        var updateRes = await _client.PutAsJsonAsync($"/api/v1/employees/{emp.Id}", updateReq);
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);

        var notif = await db.ActionNotifications
            .OrderByDescending(n => n.CreatedAtUtc)
            .FirstOrDefaultAsync(n => n.RecipientEmployeeId == manager2.Id && n.RelatedTask == emp.EmployeeCode);

        Assert.NotNull(notif);
        Assert.Contains("change their profile Reporting Manager by", notif.Title);
        Assert.DoesNotContain("Experience", notif.Title);
        Assert.DoesNotContain("Bond Status", notif.Title);
        Assert.DoesNotContain("Billable Status", notif.Title);
        Assert.DoesNotContain("Project Type", notif.Title);
        Assert.DoesNotContain("Prior Total Experience", notif.Title);
        Assert.DoesNotContain("Prior Relevant Experience", notif.Title);
        Assert.DoesNotContain("Bond Expiry Date", notif.Title);

        var log = await db.EmployeeActivityLogs
            .OrderByDescending(l => l.CreatedAtUtc)
            .FirstOrDefaultAsync(l => l.EmployeeId == emp.Id && l.Action == "Updated");

        Assert.NotNull(log);
        Assert.Equal("Updated: Reporting Manager", log.Details);
    }
}
