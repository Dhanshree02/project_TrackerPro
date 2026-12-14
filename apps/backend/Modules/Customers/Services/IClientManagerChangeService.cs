using PMS.API.Modules.Customers.DTOs;

namespace PMS.API.Modules.Customers.Services;

public interface IClientManagerChangeService
{
    Task<ManagerChangeApprovalDto> SubmitChangeRequestAsync(
        Guid clientId,
        CreateManagerChangeRequest request,
        CancellationToken ct = default);

    Task<IReadOnlyList<ManagerChangeApprovalDto>> ListForClientAsync(
        Guid clientId,
        CancellationToken ct = default);

    Task<IReadOnlyList<ManagerChangeApprovalDto>> ListApprovalsForActionCentreAsync(
        CancellationToken ct = default);

    Task<ManagerChangeApprovalDto> TakeApprovalActionAsync(
        string identifier,
        ManagerChangeActionRequest request,
        CancellationToken ct = default);

    Task<int> ProcessTwoDayEodRemindersAsync(
        DateTime? utcNowOverride = null,
        CancellationToken ct = default);
}

