using PMS.API.Modules.Projects.Models;

namespace PMS.UnitTests;

public class UnderShadowStatusTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);

    [Fact]
    public void ResolveAllocationStatus_ShadowTeamOnly_ReturnsUnderShadow()
    {
        var allocations = new[]
        {
            new ProjectTeamMember
            {
                IsShadowTeam = true,
                MemberRole = ProjectMemberRoles.ShadowTeam,
                AllocationEndDate = Today.AddDays(5),
                IsCurrentlyWorking = true
            }
        };

        var status = ProjectMemberRoles.ResolveAllocationStatus(false, allocations, Today);

        Assert.Equal("Under Shadow", status);
    }

    [Fact]
    public void ResolveAllocationStatus_RegularProjectTeam_ReturnsOccupied()
    {
        var allocations = new[]
        {
            new ProjectTeamMember
            {
                IsShadowTeam = false,
                MemberRole = ProjectMemberRoles.ProjectTeam,
                AllocationEndDate = Today.AddDays(5),
                IsCurrentlyWorking = true
            }
        };

        var status = ProjectMemberRoles.ResolveAllocationStatus(false, allocations, Today);

        Assert.Equal("Occupied", status);
    }

    [Fact]
    public void ResolveAllocationStatus_ExpiredShadowAllocation_ReturnsFree()
    {
        var allocations = new[]
        {
            new ProjectTeamMember
            {
                IsShadowTeam = true,
                MemberRole = ProjectMemberRoles.ShadowTeam,
                AllocationEndDate = Today.AddDays(-1),
                IsCurrentlyWorking = true
            }
        };

        var status = ProjectMemberRoles.ResolveAllocationStatus(false, allocations, Today);

        Assert.Equal("Free", status);
    }

    [Fact]
    public void ResolveAllocationStatus_ShadowTeamWhenOnLeave_ReturnsOnLeave()
    {
        var allocations = new[]
        {
            new ProjectTeamMember
            {
                IsShadowTeam = true,
                MemberRole = ProjectMemberRoles.ShadowTeam,
                AllocationEndDate = Today.AddDays(5),
                IsCurrentlyWorking = true
            }
        };

        var status = ProjectMemberRoles.ResolveAllocationStatus(true, allocations, Today);

        Assert.Equal("On Leave", status);
    }

    [Fact]
    public void ResolveAllocationStatus_BothShadowAndProjectTeam_ReturnsOccupied()
    {
        var allocations = new[]
        {
            new ProjectTeamMember
            {
                IsShadowTeam = true,
                MemberRole = ProjectMemberRoles.ShadowTeam,
                AllocationEndDate = Today.AddDays(5),
                IsCurrentlyWorking = true
            },
            new ProjectTeamMember
            {
                IsShadowTeam = false,
                MemberRole = ProjectMemberRoles.ProjectTeam,
                AllocationEndDate = Today.AddDays(5),
                IsCurrentlyWorking = true
            }
        };

        var status = ProjectMemberRoles.ResolveAllocationStatus(false, allocations, Today);

        Assert.Equal("Occupied", status);
    }
}

