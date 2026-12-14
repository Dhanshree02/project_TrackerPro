using PMS.API.Modules.Projects.DTOs;
using PMS.API.Modules.Projects.Models;
using PMS.API.Modules.Projects.Services;

namespace PMS.UnitTests;

public class ResourceAllocationWorkflowTests
{
    [Fact]
    public void ShouldTreatAsDirectReportImmediateApproval_WhenRequireApprovalIsTrue_ReturnsFalseEvenForReportingManager()
    {
        var rmId = Guid.NewGuid();

        var result = ProjectTeamMemberService.ShouldTreatAsDirectReportImmediateApproval(
            requireReportingManagerApproval: true,
            requesterId: rmId,
            reportingManagerId: rmId);

        Assert.False(result);
    }

    [Fact]
    public void ShouldTreatAsDirectReportImmediateApproval_WhenRequireApprovalIsFalseAndRequesterIsRm_ReturnsTrue()
    {
        var rmId = Guid.NewGuid();

        var result = ProjectTeamMemberService.ShouldTreatAsDirectReportImmediateApproval(
            requireReportingManagerApproval: false,
            requesterId: rmId,
            reportingManagerId: rmId);

        Assert.True(result);
    }

    [Fact]
    public void ShouldTreatAsDirectReportImmediateApproval_WhenRequesterIsNotRm_ReturnsFalse()
    {
        var result = ProjectTeamMemberService.ShouldTreatAsDirectReportImmediateApproval(
            requireReportingManagerApproval: false,
            requesterId: Guid.NewGuid(),
            reportingManagerId: Guid.NewGuid());

        Assert.False(result);
    }

    [Fact]
    public void CreateResourceAllocationRequest_DefaultPreservesExistingProjectBehavior()
    {
        var dto = new CreateResourceAllocationRequest(
            Guid.NewGuid(),
            new DateOnly(2026, 12, 14),
            new DateOnly(2026, 12, 31),
            "Billable",
            "Dedicated");

        Assert.False(dto.RequireReportingManagerApproval);
    }

    [Theory]
    [InlineData("Pending", false, true)]
    [InlineData("Pending", true, false)]
    [InlineData("Approved", false, false)]
    [InlineData("Rejected", false, false)]
    [InlineData("Hold", false, false)]
    [InlineData("Cancelled", false, false)]
    public void ShouldSendAllocationEodReminder_RespectsStatusAndSameDayIdempotency(
        string status,
        bool alreadyRemindedToday,
        bool expected)
    {
        var ist = TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
        var createdUtc = new DateTime(2026, 12, 14, 5, 0, 0, DateTimeKind.Utc); // 10:30 IST
        var eodUtc = new DateTime(2026, 12, 14, 12, 30, 0, DateTimeKind.Utc);    // 18:00 IST
        DateTime? lastSentUtc = alreadyRemindedToday
            ? new DateTime(2026, 12, 14, 12, 25, 0, DateTimeKind.Utc)
            : null;

        var result = ProjectTeamMemberService.ShouldSendAllocationEodReminder(
            status,
            createdUtc,
            lastSentUtc,
            eodUtc,
            ist);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ShouldSendAllocationEodReminder_NextDayEod_RepeatsReminderWhenStillPending()
    {
        var ist = TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
        var createdUtc = new DateTime(2026, 12, 14, 5, 0, 0, DateTimeKind.Utc);
        var day1SentUtc = new DateTime(2026, 12, 14, 12, 30, 0, DateTimeKind.Utc); // 14-Dec 18:00 IST
        var day2EodUtc = new DateTime(2026, 12, 15, 12, 30, 0, DateTimeKind.Utc);  // 15-Dec 18:00 IST

        var result = ProjectTeamMemberService.ShouldSendAllocationEodReminder(
            "Pending",
            createdUtc,
            day1SentUtc,
            day2EodUtc,
            ist);

        Assert.True(result);
    }

    [Fact]
    public void ProjectResourceAllocationRequest_LastEodReminderSentAtUtc_DefaultsToNull()
    {
        var req = new ProjectResourceAllocationRequest();
        Assert.Null(req.LastEodReminderSentAtUtc);
    }
}

