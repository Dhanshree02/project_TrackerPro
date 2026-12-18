using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Shared.Exceptions;
using PMS.API.Modules.Customers.Services;
using PMS.API.Modules.Customers.DTOs;
using PMS.API.Shared.Common.Wrappers;
using PMS.API.Modules.Customers.Models;
using PMS.API.Modules.Resources.Models;
using PMS.API.Modules.Users.Models;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.Audit.Services;
using PMS.API.Shared.Validation;

namespace PMS.API.Modules.Customers.Services;

public sealed class ClientService(
    AppDbContext db,
    ICurrentUserService currentUser,
    PMS.API.Modules.ActionCentre.Services.IActionNotificationService notificationService,
    IPortfolioAccessService portfolio,
    IModuleActivityLogService? activityLogs = null,
    IClientManagerChangeService? managerChangeService = null) : IClientService
{
    public async Task<PagedResult<ClientDto>> GetClientsAsync(
        int page,
        int perPage,
        string? search,
        CancellationToken ct = default)
    {
        var query = await BuildScopedQueryAsync(ct);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var needle = search.Trim().ToLower();
            query = query.Where(c =>
                c.Name.ToLower().Contains(needle) ||
                c.Industry.ToLower().Contains(needle) ||
                (c.IndustryRef != null && c.IndustryRef.Name.ToLower().Contains(needle)) ||
                (c.ContactEmail != null && c.ContactEmail.ToLower().Contains(needle)) ||
                (c.ContactName != null && c.ContactName.ToLower().Contains(needle)) ||
                (c.ContactPhone != null && c.ContactPhone.ToLower().Contains(needle)) ||
                (c.ContactDesignation != null && c.ContactDesignation.ToLower().Contains(needle)) ||
                (c.City != null && c.City.ToLower().Contains(needle)) ||
                (c.Country != null && c.Country.ToLower().Contains(needle)) ||
                (c.Notes != null && c.Notes.ToLower().Contains(needle)) ||
                (c.EngagementManager != null && c.EngagementManager.ToLower().Contains(needle)) ||
                (c.SalesManager != null && c.SalesManager.ToLower().Contains(needle)) ||
                c.Contacts.Any(ct =>
                    (ct.Name != null && ct.Name.ToLower().Contains(needle)) ||
                    (ct.Email != null && ct.Email.ToLower().Contains(needle)) ||
                    (ct.Phone != null && ct.Phone.ToLower().Contains(needle)) ||
                    (ct.Designation != null && ct.Designation.ToLower().Contains(needle))) ||
                c.SubVentures.Any(sv =>
                    sv.Name.ToLower().Contains(needle) ||
                    (sv.SubVentureCode != null && sv.SubVentureCode.ToLower().Contains(needle)) ||
                    (sv.Notes != null && sv.Notes.ToLower().Contains(needle)) ||
                    sv.Contacts.Any(sct =>
                        (sct.Name != null && sct.Name.ToLower().Contains(needle)) ||
                        (sct.Email != null && sct.Email.ToLower().Contains(needle)) ||
                        (sct.Phone != null && sct.Phone.ToLower().Contains(needle)) ||
                        (sct.Designation != null && sct.Designation.ToLower().Contains(needle)))));
        }

        var total = await query.CountAsync(ct);

        var entities = await ApplyClientGraphIncludes(query)
            .OrderBy(c => c.Name)
            .Skip((page - 1) * perPage)
            .Take(perPage)
            .ToListAsync(ct);

        var clientCodes = await GetAllClientCodesAsync(ct);
        var items = entities.Select(e => MapToDto(e, clientCodes.GetValueOrDefault(e.Id))).ToList();
        return new PagedResult<ClientDto>(items, page, perPage, total);
    }

    public async Task<ClientDto?> GetClientAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await ApplyClientGraphIncludes(await BuildScopedQueryAsync(ct))
            .FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return null;
        var clientCodes = await GetAllClientCodesAsync(ct);
        return MapToDto(entity, clientCodes.GetValueOrDefault(entity.Id));
    }

    public async Task<ClientDto> CreateClientAsync(CreateClientRequest request, CancellationToken ct = default)
    {
        var trimmedName = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
            throw new ConflictException("Customer name is required.");

        await EnsureUniqueClientNameAsync(trimmedName, excludeClientId: null, acquireLock: false, ct);

        var countryId = await ResolveCountryIdAsync(request.Country, ct);
        var client = new Client
        {
            Name = trimmedName,
            Industry = request.Industry.Trim(),
            IndustryId = await ResolveIndustryIdAsync(request.Industry, ct),
            // Logo is always derived from the client name.
            Logo = Client.LogoFromName(trimmedName),
            ContactEmail = EmailRules.NullIfEmpty(request.ContactEmail),
            ClientType = request.ClientType == "OLD" ? ClientType.Old : ClientType.New,
            EngagementManager = NormalizeManagerName(request.EngagementManager),
            EngagementManagerId = await ResolveEngagementManagerIdAsync(request.EngagementManager, ct),
            SalesManager = NormalizeManagerName(request.SalesManager),
            SalesManagerId = await ResolveSalesManagerIdAsync(request.SalesManager, ct),
            ContactName = NormalizeManagerName(request.GroupSpocName) ?? request.ContactName,
            ContactPhone = NormalizeManagerName(request.GroupSpocContact) ?? request.ContactPhone,
            ContactDesignation = request.ContactDesignation,
            ContactType = request.ContactType,
            Country = request.Country,
            CountryId = countryId,
            City = request.City,
            CityId = await ResolveCityIdAsync(request.City, countryId, ct),
            BusinessType = request.BusinessType,
            BillingMedium = NormalizeBillingMedium(request.BillingMedium),
            GroupSpocName = NormalizeManagerName(request.GroupSpocName),
            GroupSpocContact = NormalizeManagerName(request.GroupSpocContact),
            ClientCode = await ReserveClientCodeAsync(request.ClientCode, ct),
            GroupSpocPhoneCode = NormalizeManagerName(request.GroupSpocPhoneCode),
            CreatedByName = NormalizeManagerName(request.CreatedByName) ?? NormalizeManagerName(currentUser.Name),
            Notes = request.Notes,
            KycDocumentName = request.KycDocumentName,
            CustomerSince = TodayIst(),
        };

        var subVentureInputs = request.SubVentures ?? [];
        client.SubVentures = subVentureInputs
            .Select(s => new SubVenture
            {
                ClientId = client.Id,
                Name = s.Name.Trim(),
                Notes = string.IsNullOrWhiteSpace(s.Notes) ? null : s.Notes.Trim(),
            })
            .ToList();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnsureUniqueClientNameAsync(trimmedName, excludeClientId: null, acquireLock: true, ct);
        client.ClientCode = await AllocateClientCodeAsync(ct);
        db.Clients.Add(client);
        await AssignMissingSubVentureCodesAsync(client.Id, client.SubVentures, ct);
        await SaveClientChangesAsync(trimmedName, ct);

        await PersistContactsAsync(client, request.Contacts, subVentureInputs, ct);
        await tx.CommitAsync(ct);

        var created = await LoadClientGraphAsync(client.Id, ct);
        var clientCodes = await GetAllClientCodesAsync(ct);

        await notificationService.NotifyCustomerOnboardedAsync(
            created.Id,
            created.Name,
            clientCodes.GetValueOrDefault(created.Id) ?? created.ClientCode,
            created.CreatedByName,
            created.EngagementManagerId,
            created.EngagementManager,
            created.SalesManagerId,
            created.SalesManager,
            ct);

        foreach (var sv in created.SubVentures)
        {
            await notificationService.NotifySubVentureOnboardedAsync(
                created.Id,
                created.Name,
                sv.Id,
                sv.Name,
                sv.SubVentureCode,
                created.CreatedByName,
                created.EngagementManagerId,
                created.EngagementManager,
                created.SalesManagerId,
                created.SalesManager,
                ct);
        }

        if (activityLogs is not null)
        {
            await activityLogs.LogAsync(
                AuditModuleNames.Customers,
                "Customer",
                created.Id.ToString(),
                created.Name,
                AuditActionNames.Created,
                $"Created customer {created.Name} with {created.SubVentures.Count} sub-venture(s).",
                ct);
        }

        return MapToDto(created, clientCodes.GetValueOrDefault(created.Id));
    }

    public async Task<ClientDto?> UpdateClientAsync(Guid id, UpdateClientRequest request, CancellationToken ct = default)
    {
        var client = await ApplyClientGraphIncludes(await BuildScopedQueryAsync(ct))
            .FirstOrDefaultAsync(c => c.Id == id, ct);
        if (client is null) return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var previousClientName = client.Name;
        var previousEm = client.EngagementManager;
        var previousEmId = client.EngagementManagerId;
        var previousSm = client.SalesManager;
        var previousSmId = client.SalesManagerId;
        var emChanged = false;
        var smChanged = false;
        var clientProfileChanged = false;
        var changedFields = new List<string>();

        if (request.Name is not null)
        {
            var trimmedName = request.Name.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
                throw new ConflictException("Customer name is required.");

            if (!string.Equals(client.Name, trimmedName, StringComparison.Ordinal))
            {
                await EnsureUniqueClientNameAsync(trimmedName, excludeClientId: client.Id, acquireLock: true, ct);

                client.Name = trimmedName;
                client.Logo = Client.LogoFromName(client.Name);
                clientProfileChanged = true;
                changedFields.Add("Name");
            }
        }
        if (request.Industry is not null)
        {
            var trimmedIndustry = request.Industry.Trim();
            if (!string.Equals(client.Industry, trimmedIndustry, StringComparison.Ordinal))
            {
                client.Industry = trimmedIndustry;
                client.IndustryId = await ResolveIndustryIdAsync(request.Industry, ct);
                clientProfileChanged = true;
                changedFields.Add("Industry");
            }
        }
        if (request.Logo is not null && !string.Equals(client.Logo, request.Logo, StringComparison.Ordinal))
        {
            client.Logo = request.Logo;
            clientProfileChanged = true;
            changedFields.Add("Logo");
        }
        if (request.ContactEmail is not null)
        {
            var normalizedEmail = EmailRules.NullIfEmpty(request.ContactEmail);
            if (!string.Equals(client.ContactEmail, normalizedEmail, StringComparison.OrdinalIgnoreCase))
            {
                client.ContactEmail = normalizedEmail;
                clientProfileChanged = true;
                changedFields.Add("Contact Email");
            }
        }
        if (request.ClientType is not null)
        {
            var newClientType = request.ClientType == "OLD" ? ClientType.Old : ClientType.New;
            if (client.ClientType != newClientType)
            {
                client.ClientType = newClientType;
                clientProfileChanged = true;
                changedFields.Add("Client Type");
            }
        }
        if (request.Status is not null &&
            Enum.TryParse<ClientStatus>(request.Status, ignoreCase: true, out var status))
        {
            if (client.Status != status)
            {
                client.Status = status;
                clientProfileChanged = true;
                changedFields.Add("Status");
            }
        }

        string? pendingEmChange = null;
        string? pendingSmChange = null;
        if (request.EngagementManager is not null)
        {
            var normalizedEm = NormalizeManagerName(request.EngagementManager);
            if (!string.Equals(previousEm, normalizedEm, StringComparison.OrdinalIgnoreCase))
            {
                if (managerChangeService is not null && !string.IsNullOrWhiteSpace(normalizedEm))
                {
                    pendingEmChange = normalizedEm;
                }
                else
                {
                    client.EngagementManager = normalizedEm;
                    client.EngagementManagerId = await ResolveEngagementManagerIdAsync(request.EngagementManager, ct);
                    emChanged = true;
                }
            }
        }
        if (request.SalesManager is not null)
        {
            var normalizedSm = NormalizeManagerName(request.SalesManager);
            if (!string.Equals(previousSm, normalizedSm, StringComparison.OrdinalIgnoreCase))
            {
                if (managerChangeService is not null && !string.IsNullOrWhiteSpace(normalizedSm))
                {
                    pendingSmChange = normalizedSm;
                }
                else
                {
                    client.SalesManager = normalizedSm;
                    client.SalesManagerId = await ResolveSalesManagerIdAsync(request.SalesManager, ct);
                    smChanged = true;
                }
            }
        }
        if (request.ContactName is not null && !string.Equals(client.ContactName, request.ContactName, StringComparison.Ordinal))
        {
            client.ContactName = request.ContactName;
            clientProfileChanged = true;
            changedFields.Add("Contact Name");
        }
        if (request.ContactPhone is not null && !string.Equals(client.ContactPhone, request.ContactPhone, StringComparison.Ordinal))
        {
            client.ContactPhone = request.ContactPhone;
            clientProfileChanged = true;
            changedFields.Add("Contact Phone");
        }
        if (request.ContactDesignation is not null && !string.Equals(client.ContactDesignation, request.ContactDesignation, StringComparison.Ordinal))
        {
            client.ContactDesignation = request.ContactDesignation;
            clientProfileChanged = true;
            changedFields.Add("Contact Designation");
        }
        if (request.ContactType is not null && !string.Equals(client.ContactType, request.ContactType, StringComparison.Ordinal))
        {
            client.ContactType = request.ContactType;
            clientProfileChanged = true;
            changedFields.Add("Contact Type");
        }
        if (request.Country is not null && !string.Equals(client.Country, request.Country, StringComparison.Ordinal))
        {
            client.Country = request.Country;
            client.CountryId = await ResolveCountryIdAsync(request.Country, ct);
            clientProfileChanged = true;
            changedFields.Add("Country");
        }
        if (request.City is not null && !string.Equals(client.City, request.City, StringComparison.Ordinal))
        {
            client.City = request.City;
            client.CityId = await ResolveCityIdAsync(request.City, client.CountryId, ct);
            clientProfileChanged = true;
            changedFields.Add("City");
        }
        if (request.BusinessType is not null && !string.Equals(client.BusinessType, request.BusinessType, StringComparison.Ordinal))
        {
            client.BusinessType = request.BusinessType;
            clientProfileChanged = true;
            changedFields.Add("Business Type");
        }
        if (request.BillingMedium is not null)
        {
            var normalizedBilling = NormalizeBillingMedium(request.BillingMedium);
            if (!string.Equals(client.BillingMedium, normalizedBilling, StringComparison.OrdinalIgnoreCase))
            {
                client.BillingMedium = normalizedBilling;
                clientProfileChanged = true;
                changedFields.Add("Billing Medium");
            }
        }
        if (request.GroupSpocName is not null)
        {
            var normSpoc = NormalizeManagerName(request.GroupSpocName);
            if (!string.Equals(client.GroupSpocName, normSpoc, StringComparison.OrdinalIgnoreCase))
            {
                client.GroupSpocName = normSpoc;
                client.ContactName = client.GroupSpocName;
                clientProfileChanged = true;
                changedFields.Add("Group SPOC Name");
            }
        }
        if (request.GroupSpocContact is not null)
        {
            var normContact = NormalizeManagerName(request.GroupSpocContact);
            if (!string.Equals(client.GroupSpocContact, normContact, StringComparison.OrdinalIgnoreCase))
            {
                client.GroupSpocContact = normContact;
                client.ContactPhone = client.GroupSpocContact;
                clientProfileChanged = true;
                changedFields.Add("Group SPOC Contact");
            }
        }
        if (request.GroupSpocPhoneCode is not null)
        {
            var normPhoneCode = NormalizeManagerName(request.GroupSpocPhoneCode);
            if (!string.Equals(client.GroupSpocPhoneCode, normPhoneCode, StringComparison.OrdinalIgnoreCase))
            {
                client.GroupSpocPhoneCode = normPhoneCode;
                clientProfileChanged = true;
                changedFields.Add("Group SPOC Phone Code");
            }
        }
        if (request.CreatedByName is not null && string.IsNullOrWhiteSpace(client.CreatedByName))
        {
            client.CreatedByName = NormalizeManagerName(request.CreatedByName);
            clientProfileChanged = true;
            changedFields.Add("Created By Name");
        }
        if (request.Notes is not null && !string.Equals(client.Notes, request.Notes, StringComparison.Ordinal))
        {
            client.Notes = request.Notes;
            clientProfileChanged = true;
            changedFields.Add("Notes");
        }
        if (request.KycDocumentName is not null && !string.Equals(client.KycDocumentName, request.KycDocumentName, StringComparison.Ordinal))
        {
            client.KycDocumentName = request.KycDocumentName;
        }
        if (request.Contacts is not null)
        {
            if (ContactsHaveChanged(client.Contacts, request.Contacts))
            {
                clientProfileChanged = true;
                changedFields.Add("Contacts");
            }
        }

        var newlyAddedSubVentures = new List<SubVenture>();
        var editedSubVentures = new List<(SubVenture SubVenture, List<string> ChangedFields)>();
        var renamedSubVentures = new Dictionary<Guid, (string OldName, string NewName)>();
        if (request.SubVentures is not null)
        {
            // The incoming list is the full desired set. An id updates that row, including a rename.
            // A row without an id is matched by name, or added when the name is new.
            var incoming = request.SubVentures;
            var seenSvNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var svInput in incoming)
            {
                var svName = svInput.Name?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(svName))
                    throw new ConflictException("Sub-venture name is required.");
                if (!seenSvNames.Add(svName))
                    throw new ConflictException($"A sub-venture named '{svName}' already exists for this customer.");
            }

            var existing = client.SubVentures.ToList();

            bool Kept(SubVenture ex) => incoming.Any(i =>
                (i.Id is Guid id && id == ex.Id) ||
                (i.Id is null && string.Equals(i.Name, ex.Name, StringComparison.OrdinalIgnoreCase)));

            foreach (var ex in existing)
            {
                if (!Kept(ex))
                    client.SubVentures.Remove(ex);
            }

            foreach (var input in incoming)
            {
                SubVenture? match;
                if (input.Id is Guid subVentureId)
                {
                    match = existing.FirstOrDefault(e => e.Id == subVentureId);
                    if (match is null)
                        throw new NotFoundException($"Sub-venture '{subVentureId}' was not found for this client.");
                }
                else
                {
                    match = existing.FirstOrDefault(e =>
                        string.Equals(e.Name, input.Name, StringComparison.OrdinalIgnoreCase));
                }

                if (match is not null)
                {
                    var trimmedName = input.Name.Trim();
                    var trimmedNotes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
                    var trimmedKyc = string.IsNullOrWhiteSpace(input.KycDocumentName) ? null : input.KycDocumentName.Trim();

                    var svChangedFields = new List<string>();

                    if (!string.Equals(match.Name, trimmedName, StringComparison.Ordinal))
                    {
                        renamedSubVentures[match.Id] = (match.Name, trimmedName);
                        match.Name = trimmedName;
                        svChangedFields.Add("Name");
                    }

                    if (!string.Equals(match.Notes, trimmedNotes, StringComparison.Ordinal))
                    {
                        match.Notes = trimmedNotes;
                        svChangedFields.Add("Notes");
                    }

                    if (input.KycDocumentName is not null && !string.Equals(match.KycDocumentName, trimmedKyc, StringComparison.Ordinal))
                    {
                        match.KycDocumentName = trimmedKyc;
                        svChangedFields.Add("KYC Document");
                    }

                    if (input.Contacts is not null && ContactsHaveChanged(match.Contacts, input.Contacts))
                    {
                        svChangedFields.Add("Contacts");
                    }

                    if (svChangedFields.Count > 0)
                    {
                        editedSubVentures.Add((match, svChangedFields));
                    }
                }
                else
                {
                    var subVenture = new SubVenture
                    {
                        ClientId = client.Id,
                        Name = input.Name.Trim(),
                        Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                        KycDocumentName = string.IsNullOrWhiteSpace(input.KycDocumentName) ? null : input.KycDocumentName.Trim()
                    };
                    db.SubVentures.Add(subVenture);
                    newlyAddedSubVentures.Add(subVenture);
                }
            }
        }

        await AssignMissingSubVentureCodesAsync(client.Id, client.SubVentures, ct);
        await SaveClientChangesAsync(client.Name, ct);

        var renamedProjectCount = await CascadeRenameToProjectsAsync(
            client,
            previousClientName,
            renamedSubVentures,
            ct);

        if (request.SubVentures is not null || request.Contacts is not null)
        {
            await PersistContactsAsync(client, request.Contacts, request.SubVentures, ct);
        }

        await tx.CommitAsync(ct);

        if (managerChangeService is not null)
        {
            if (pendingEmChange is not null)
            {
                await managerChangeService.SubmitChangeRequestAsync(
                    client.Id,
                    new CreateManagerChangeRequest("Engagement Manager", pendingEmChange),
                    ct);
            }
            if (pendingSmChange is not null)
            {
                await managerChangeService.SubmitChangeRequestAsync(
                    client.Id,
                    new CreateManagerChangeRequest("Sales Manager", pendingSmChange),
                    ct);
            }
        }

        var updated = await LoadClientGraphAsync(client.Id, ct);
        var clientCodes = await GetAllClientCodesAsync(ct);

        if (emChanged && !string.IsNullOrWhiteSpace(updated.EngagementManager))
        {
            await notificationService.NotifyCustomerManagerChangedAsync(
                updated.Id,
                updated.Name,
                clientCodes.GetValueOrDefault(updated.Id),
                "Engagement Manager",
                updated.EngagementManager,
                updated.EngagementManagerId,
                previousEm,
                previousEmId,
                currentUser.Name,
                ct);
        }

        if (smChanged && !string.IsNullOrWhiteSpace(updated.SalesManager))
        {
            await notificationService.NotifyCustomerManagerChangedAsync(
                updated.Id,
                updated.Name,
                clientCodes.GetValueOrDefault(updated.Id),
                "Sales Manager",
                updated.SalesManager,
                updated.SalesManagerId,
                previousSm,
                previousSmId,
                currentUser.Name,
                ct);
        }

        if (clientProfileChanged)
        {
            await notificationService.NotifyCustomerEditedAsync(
                updated.Id,
                updated.Name,
                clientCodes.GetValueOrDefault(updated.Id),
                currentUser.Name,
                changedFields,
                updated.EngagementManagerId,
                updated.EngagementManager,
                updated.SalesManagerId,
                updated.SalesManager,
                ct);
        }

        foreach (var (sv, svChangedFields) in editedSubVentures)
        {
            var svCode = updated.SubVentures.FirstOrDefault(s => s.Id == sv.Id)?.SubVentureCode;
            await notificationService.NotifySubVentureEditedAsync(
                updated.Id,
                updated.Name,
                sv.Id,
                sv.Name,
                svCode,
                currentUser.Name,
                svChangedFields,
                updated.EngagementManagerId,
                updated.EngagementManager,
                updated.SalesManagerId,
                updated.SalesManager,
                ct);
        }

        foreach (var sv in newlyAddedSubVentures)
        {
            var svCode = updated.SubVentures.FirstOrDefault(s => s.Id == sv.Id)?.SubVentureCode;
            await notificationService.NotifySubVentureOnboardedAsync(
                updated.Id,
                updated.Name,
                sv.Id,
                sv.Name,
                svCode,
                currentUser.Name,
                updated.EngagementManagerId,
                updated.EngagementManager,
                updated.SalesManagerId,
                updated.SalesManager,
                ct);
        }

        if (activityLogs is not null)
        {
            var summary = $"Updated customer {updated.Name}.";
            if (newlyAddedSubVentures.Count > 0 || editedSubVentures.Count > 0)
            {
                summary = $"Updated customer {updated.Name} (added {newlyAddedSubVentures.Count} sub-venture(s), updated {editedSubVentures.Count} sub-venture(s)).";
            }
            if (renamedProjectCount > 0)
            {
                summary += $" Renamed {renamedProjectCount} project(s).";
            }

            await activityLogs.LogAsync(
                AuditModuleNames.Customers,
                "Customer",
                updated.Id.ToString(),
                updated.Name,
                AuditActionNames.Updated,
                summary,
                ct);
        }

        return MapToDto(updated, clientCodes.GetValueOrDefault(updated.Id));
    }

    public async Task<bool> SoftDeleteClientAsync(Guid id, CancellationToken ct = default)
    {
        var client = await (await BuildScopedQueryAsync(ct)).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (client is null) return false;

        db.Clients.Remove(client); // SaveChanges converts to soft delete (DeletedAtUtc)
        await db.SaveChangesAsync(ct);

        if (activityLogs is not null)
        {
            await activityLogs.LogAsync(
                AuditModuleNames.Customers,
                "Customer",
                client.Id.ToString(),
                client.Name,
                AuditActionNames.Deleted,
                $"Deleted customer {client.Name}.",
                ct);
        }

        return true;
    }

    public async Task<string> GetNextClientCodeAsync(CancellationToken ct = default)
    {
        var codes = await db.Clients.IgnoreQueryFilters()
            .Where(c => c.ClientCode != null && c.ClientCode != "")
            .Select(c => c.ClientCode!)
            .ToListAsync(ct);
        return NextClientCode(codes);
    }

    private async Task<string> AllocateClientCodeAsync(CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtext('client_code_seq'));");
        var codes = await db.Clients.IgnoreQueryFilters()
            .Where(c => c.ClientCode != null && c.ClientCode != "")
            .Select(c => c.ClientCode!)
            .ToListAsync(ct);
        return NextClientCode(codes);
    }

    private static string NextClientCode(IEnumerable<string> existing)
    {
        var max = 0;
        foreach (var code in existing)
        {
            var digits = new string(code.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var n) && n > max) max = n;
        }
        return "C" + (max + 1).ToString("D3");
    }

    private async Task EnsureClientCodeColumnAsync(CancellationToken ct)
    {
        var clients = db.TableName<Client>();
        await db.Database.ExecuteSqlRawAsync(
            $"""
            ALTER TABLE {clients} ADD COLUMN IF NOT EXISTS "ClientCode" character varying(20);
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_clients_ClientCode" ON {clients} ("ClientCode");
            """,
            ct);
    }

    private async Task<Dictionary<Guid, string>> GetAllClientCodesAsync(CancellationToken ct)
    {
        await EnsureClientCodeColumnAsync(ct);
        var rows = await db.Clients
            .IgnoreQueryFilters()
            .OrderBy(c => c.CreatedAtUtc)
            .Select(c => new { c.Id, c.ClientCode })
            .ToListAsync(ct);

        var dict = new Dictionary<Guid, string>(rows.Count);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.ClientCode)) continue;
            dict[row.Id] = row.ClientCode;
            used.Add(row.ClientCode);
        }

        var next = 0;
        foreach (var row in rows)
        {
            if (dict.ContainsKey(row.Id)) continue;
            string code;
            do
            {
                next++;
                code = "C" + next.ToString("D3");
            }
            while (used.Contains(code));
            dict[row.Id] = code;
            used.Add(code);
        }

        return dict;
    }

    /// <summary>
    /// Keeps a typed Customer ID. Customers created before this field keep the order-based code.
    /// </summary>
    private async Task<string?> ReserveClientCodeAsync(string? raw, CancellationToken ct)
    {
        var code = NormalizeClientCode(raw);
        if (code is null) return null;

        var existing = await GetAllClientCodesAsync(ct);
        if (existing.Values.Any(value => string.Equals(value, code, StringComparison.OrdinalIgnoreCase)))
            throw new ConflictException($"Customer ID '{code}' is already in use.");

        return code;
    }

    private static string? NormalizeClientCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim().ToUpperInvariant();
        var numbered = Regex.Match(trimmed, @"^(?:CUST-|CL-|C-?)0*(\d+)$", RegexOptions.IgnoreCase);
        if (numbered.Success)
            return "C" + int.Parse(numbered.Groups[1].Value).ToString("D3");
        if (!Regex.IsMatch(trimmed, @"^[A-Z0-9][A-Z0-9-]{0,19}$"))
            throw new ConflictException("Customer ID can use letters, numbers, and hyphens only.");
        return trimmed;
    }

    public async Task<IReadOnlyList<string>> GetIndustriesAsync(CancellationToken ct = default)
    {
        return await db.Industries
            .Where(i => i.IsActive)
            .OrderBy(i => i.Name)
            .Select(i => i.Name)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Global roles see every customer. An Engagement Manager sees customers where they are the
    /// Engagement Manager. A Sales Manager sees customers where they are the Sales Manager.
    /// A Senior Project Manager still matches by name. Everyone else sees explicit assignments.
    /// </summary>
    private async Task<IQueryable<Client>> BuildScopedQueryAsync(CancellationToken ct)
    {
        var query = db.Clients.AsQueryable();
        var access = await portfolio.ResolveAsync(ct);
        if (access.Unrestricted) return query;

        if (access.LimitsToAssignments)
        {
            var id = access.EmployeeId;
            var name = access.EmployeeName;
            if (id is null && string.IsNullOrWhiteSpace(name))
                return query.Where(_ => false);

            return query.Where(c =>
                (access.EngagementManager && (
                    (id != null && c.EngagementManagerId == id) ||
                    (name != null && c.EngagementManager == name)))
                || (access.SalesManager && (
                    (id != null && c.SalesManagerId == id) ||
                    (name != null && c.SalesManager == name))));
        }

        var role = currentUser.Role;
        var userId = currentUser.UserId;
        var isSeniorPm = string.Equals(role, "SeniorPm", StringComparison.OrdinalIgnoreCase);
        if (isSeniorPm && !string.IsNullOrWhiteSpace(currentUser.Name))
        {
            var name = currentUser.Name;
            return query.Where(c =>
                c.EngagementManager == name ||
                (c.EngagementManagerRef != null && c.EngagementManagerRef.FirstName + " " + c.EngagementManagerRef.LastName == name) ||
                (userId.HasValue && c.Assignments.Any(a => a.UserId == userId.Value)));
        }

        if (userId.HasValue)
        {
            var uid = userId.Value;
            return query.Where(c => c.Assignments.Any(a => a.UserId == uid));
        }

        return query.Where(_ => false);
    }

    private static ClientContactEntity ToClientContact(Guid clientId, ClientContactDto c) => new()
    {
        ClientId = clientId,
        SubVentureId = null,
        Name = c.Name,
        Email = EmailRules.NullIfEmpty(c.Email),
        Phone = c.Phone,
        Country = NormalizeManagerName(c.Country),
        PhoneCode = NormalizeManagerName(c.PhoneCode),
        Designation = c.Designation,
        ContactType = c.ContactType,
    };

    private static ClientContactEntity ToSubVentureContact(Guid subVentureId, ClientContactDto c) => new()
    {
        ClientId = null,
        SubVentureId = subVentureId,
        Name = c.Name,
        Email = EmailRules.NullIfEmpty(c.Email),
        Phone = c.Phone,
        Country = NormalizeManagerName(c.Country),
        PhoneCode = NormalizeManagerName(c.PhoneCode),
        Designation = c.Designation,
        ContactType = c.ContactType,
    };

    /// <summary>
    /// Fills <see cref="SubVenture.SubVentureCode"/> on rows that do not have one yet.
    /// Holds a per-client advisory lock so two concurrent creates cannot take the same sequence.
    /// Existing codes are left as they are.
    /// </summary>
    private async Task AssignMissingSubVentureCodesAsync(
        Guid clientId,
        IEnumerable<SubVenture> ventures,
        CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtext('subventure_seq_' || {0}));",
            clientId.ToString());

        var pending = ventures.ToList();
        foreach (var entry in db.ChangeTracker.Entries<SubVenture>())
        {
            if (entry.Entity.ClientId == clientId
                && entry.State == EntityState.Added
                && !pending.Contains(entry.Entity))
            {
                pending.Add(entry.Entity);
            }
        }

        var existing = await db.SubVentures
            .IgnoreQueryFilters()
            .Where(s => s.ClientId == clientId && s.SubVentureCode != null && s.SubVentureCode != "")
            .Select(s => s.SubVentureCode!)
            .ToListAsync(ct);

        var clientCode = db.ChangeTracker.Entries<Client>()
            .Select(e => e.Entity)
            .FirstOrDefault(c => c.Id == clientId && !string.IsNullOrWhiteSpace(c.ClientCode))
            ?.ClientCode;
        if (string.IsNullOrWhiteSpace(clientCode))
        {
            clientCode = await db.Clients.IgnoreQueryFilters()
                .Where(c => c.Id == clientId)
                .Select(c => c.ClientCode)
                .FirstOrDefaultAsync(ct);
        }
        if (string.IsNullOrWhiteSpace(clientCode))
        {
            var codes = await GetAllClientCodesAsync(ct);
            clientCode = codes.GetValueOrDefault(clientId) ?? "C001";
        }

        var prefix = clientCode.Trim();
        var max = 0;
        foreach (var code in existing)
        {
            if (!string.Equals(SubVentureCodes.PrefixOf(code), prefix, StringComparison.OrdinalIgnoreCase))
                continue;
            var n = SubVentureCodes.ReadSequence(code);
            if (n > max) max = n;
        }
        foreach (var sv in pending)
        {
            if (string.IsNullOrWhiteSpace(sv.SubVentureCode)) continue;
            if (!string.Equals(SubVentureCodes.PrefixOf(sv.SubVentureCode), prefix, StringComparison.OrdinalIgnoreCase))
                continue;
            var n = SubVentureCodes.ReadSequence(sv.SubVentureCode);
            if (n > max) max = n;
        }

        var used = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        foreach (var sv in pending)
        {
            if (!string.IsNullOrWhiteSpace(sv.SubVentureCode)) continue;

            string code;
            do
            {
                max++;
                code = SubVentureCodes.Format(prefix, max);
            }
            while (used.Contains(code)
                || await db.SubVentures.IgnoreQueryFilters().AnyAsync(s => s.SubVentureCode == code, ct));

            used.Add(code);
            sv.SubVentureCode = code;
        }
    }

    private static bool HasContactContent(ClientContactDto c) =>
        !string.IsNullOrWhiteSpace(c.Name) ||
        !string.IsNullOrWhiteSpace(c.Email) ||
        !string.IsNullOrWhiteSpace(c.Phone);

    private static bool HasContactContent(ClientContactEntity c) =>
        !string.IsNullOrWhiteSpace(c.Name) ||
        !string.IsNullOrWhiteSpace(c.Email) ||
        !string.IsNullOrWhiteSpace(c.Phone);

    private static bool ContactsHaveChanged(
        IEnumerable<ClientContactEntity>? existing,
        IEnumerable<ClientContactDto>? incoming)
    {
        var exList = (existing ?? Enumerable.Empty<ClientContactEntity>())
            .Where(c => c.DeletedAtUtc == null && HasContactContent(c))
            .ToList();

        var inList = (incoming ?? Enumerable.Empty<ClientContactDto>())
            .Where(HasContactContent)
            .ToList();

        if (exList.Count != inList.Count)
            return true;

        var matched = new bool[exList.Count];
        foreach (var n in inList)
        {
            var found = false;
            for (int i = 0; i < exList.Count; i++)
            {
                if (matched[i]) continue;
                var e = exList[i];
                if (string.Equals(e.Name?.Trim(), n.Name?.Trim(), StringComparison.Ordinal) &&
                    string.Equals(e.Email?.Trim(), n.Email?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(e.Phone?.Trim(), n.Phone?.Trim(), StringComparison.Ordinal) &&
                    string.Equals(e.Designation?.Trim(), n.Designation?.Trim(), StringComparison.Ordinal) &&
                    string.Equals(e.ContactType?.Trim(), n.ContactType?.Trim(), StringComparison.Ordinal) &&
                    string.Equals(e.Country?.Trim(), n.Country?.Trim(), StringComparison.Ordinal))
                {
                    matched[i] = true;
                    found = true;
                    break;
                }
            }
            if (!found)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Persists contacts as standalone rows with exactly one owner FK (ClientId XOR SubVentureId),
    /// bypassing EF navigation-collection fixup which would otherwise set both FKs and trip
    /// CK_client_contacts_exactly_one_owner. Replace semantics: existing contacts for the
    /// client and its sub-ventures are soft-deleted, then the desired set is inserted.
    /// </summary>
    private async Task PersistContactsAsync(
        Client client,
        List<ClientContactDto>? clientContacts,
        List<SubVentureInput>? subVentureInputs,
        CancellationToken ct)
    {
        var subVentureIds = client.SubVentures.Select(s => s.Id).ToList();

        var existing = await db.ClientContacts
            .Where(c => c.ClientId == client.Id
                || (c.SubVentureId != null && subVentureIds.Contains(c.SubVentureId.Value)))
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        var userId = currentUser.UserId;
        foreach (var c in existing)
        {
            c.DeletedAtUtc = now;
            c.UpdatedAtUtc = now;
            c.UpdatedBy = userId;
        }
        await db.SaveChangesAsync(ct);

        // Detach old soft-deleted contacts so that subsequent collection reassignments (e.g. sv.Contacts)
        // do not cause EF Core relationship fixup to nullify SubVentureId / ClientId and trigger
        // CK_client_contacts_exactly_one_owner during subsequent SaveChangesAsync calls (such as in notifications).
        foreach (var c in existing)
        {
            db.Entry(c).State = EntityState.Detached;
        }

        var toAdd = new List<ClientContactEntity>();

        foreach (var c in clientContacts ?? [])
        {
            if (HasContactContent(c))
                toAdd.Add(ToClientContact(client.Id, c));
        }

        if (subVentureInputs is not null)
        {
            foreach (var input in subVentureInputs)
            {
                var sv = client.SubVentures.FirstOrDefault(s =>
                    (input.Id.HasValue && s.Id == input.Id.Value) ||
                    string.Equals(s.Name, input.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                if (sv is null) continue;

                foreach (var c in input.Contacts ?? [])
                {
                    if (HasContactContent(c))
                        toAdd.Add(ToSubVentureContact(sv.Id, c));
                }
            }
        }

        if (toAdd.Count > 0)
        {
            await FillContactPhoneCodesAsync(toAdd, ct);
            db.ClientContacts.AddRange(toAdd);
            await db.SaveChangesAsync(ct);
        }

        // Populate navigation collections for the DTO projection.
        client.Contacts = toAdd.Where(c => c.ClientId == client.Id).ToList();
        foreach (var sv in client.SubVentures)
        {
            sv.Contacts = toAdd.Where(c => c.SubVentureId == sv.Id).ToList();
        }
    }

    private async Task<Guid?> ResolveIndustryIdAsync(string? industryName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(industryName)) return null;
        var trimmed = industryName.Trim();
        var needle = trimmed.ToLower();
        var existing = await db.Industries.FirstOrDefaultAsync(i => i.Name.ToLower() == needle, ct);
        return existing?.Id;
    }

    private async Task FillContactPhoneCodesAsync(List<ClientContactEntity> contacts, CancellationToken ct)
    {
        var names = contacts
            .Where(c => !string.IsNullOrWhiteSpace(c.Country) && string.IsNullOrWhiteSpace(c.PhoneCode))
            .Select(c => c.Country!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (names.Count == 0) return;

        var rows = await db.Countries
            .Where(c => names.Contains(c.Name) || names.Contains(c.Code))
            .Select(c => new { c.Name, c.Code, c.PhoneCode })
            .ToListAsync(ct);

        foreach (var contact in contacts)
        {
            if (string.IsNullOrWhiteSpace(contact.Country) || !string.IsNullOrWhiteSpace(contact.PhoneCode))
                continue;
            var match = rows.FirstOrDefault(r =>
                string.Equals(r.Name, contact.Country, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(r.Code, contact.Country, StringComparison.OrdinalIgnoreCase));
            if (match is not null) contact.PhoneCode = match.PhoneCode;
        }
    }

    private async Task<Guid?> ResolveCountryIdAsync(string? countryName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(countryName)) return null;
        var trimmed = countryName.Trim();
        var existing = await db.Countries.FirstOrDefaultAsync(
            c => c.Name == trimmed || c.Code == trimmed, ct);
        return existing?.Id;
    }

    private async Task<Guid?> ResolveCityIdAsync(string? cityName, Guid? countryId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cityName)) return null;
        var trimmed = cityName.Trim();
        var query = db.Cities.Where(c => c.Name == trimmed);
        if (countryId is not null)
        {
            query = query.Where(c => c.CountryId == countryId);
        }

        var existing = await query.FirstOrDefaultAsync(ct);
        return existing?.Id;
    }

    private async Task<Guid?> ResolveEngagementManagerIdAsync(string? managerName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(managerName)) return null;
        var trimmed = managerName.Trim();
        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var first = parts[0];
        var last = parts.Length > 1 ? string.Join(' ', parts.Skip(1)) : string.Empty;

        var employee = await db.Employees
            .Include(e => e.Designation)
            .Where(e =>
                (e.FirstName + " " + e.LastName).Trim().ToLower() == trimmed.ToLower() ||
                (e.FirstName == first && (last.Length == 0 || e.LastName == last)))
            .OrderByDescending(e =>
                e.Designation != null && (
                    e.Designation.Name == "Delivery Account Manager - I" ||
                    e.Designation.Name == "Delivery Account Manager - II" ||
                    e.Designation.Name == "Senior Delivery Account Manager - I" ||
                    e.Designation.Name == "Senior Delivery Account Manager - II" ||
                    e.Designation.Name == "Engagement Manager"))
            .FirstOrDefaultAsync(ct);

        return employee?.Id;
    }

    private async Task<Guid?> ResolveSalesManagerIdAsync(string? managerName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(managerName)) return null;
        var trimmed = managerName.Trim();
        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var first = parts[0];
        var last = parts.Length > 1 ? string.Join(' ', parts.Skip(1)) : string.Empty;

        var employee = await db.Employees
            .Include(e => e.Designation)
            .Where(e =>
                (e.FirstName + " " + e.LastName).Trim().ToLower() == trimmed.ToLower() ||
                (e.FirstName == first && (last.Length == 0 || e.LastName == last)))
            .OrderByDescending(e =>
                e.Designation != null && (
                    e.Designation.Name == "Business Development Associate - I" ||
                    e.Designation.Name == "Customer Success Representative - II" ||
                    e.Designation.Name == "Sales Manager" ||
                    e.Designation.Name.Contains("Sales")))
            .FirstOrDefaultAsync(ct);

        return employee?.Id;
    }

    private static IQueryable<Client> ApplyClientGraphIncludes(IQueryable<Client> query) =>
        query
            .Include(c => c.IndustryRef)
            .Include(c => c.CountryRef)
            .Include(c => c.CityRef)
            .Include(c => c.EngagementManagerRef)
            .Include(c => c.SalesManagerRef)
            .Include(c => c.Contacts)
            .Include(c => c.SubVentures)
            .ThenInclude(s => s.Contacts);

    private Task<Client> LoadClientGraphAsync(Guid id, CancellationToken ct) =>
        ApplyClientGraphIncludes(db.Clients)
            .FirstAsync(c => c.Id == id, ct);

    public async Task<ClientDto?> SetClientKycAsync(Guid id, string fileName, string relativePath, CancellationToken ct = default)
    {
        var client = await ApplyClientGraphIncludes(await BuildScopedQueryAsync(ct))
            .FirstOrDefaultAsync(c => c.Id == id, ct);
        if (client is null) return null;
        var nextName = string.IsNullOrWhiteSpace(fileName) ? client.KycDocumentName : fileName.Trim();
        var nextPath = string.IsNullOrWhiteSpace(relativePath) ? client.KycDocumentPath : relativePath.Trim();
        var kycReplaced = IsKycReplacement(client.KycDocumentName, client.KycDocumentPath, nextName, nextPath);
        client.KycDocumentName = nextName;
        client.KycDocumentPath = nextPath;
        await db.SaveChangesAsync(ct);

        var reloaded = await LoadClientGraphAsync(client.Id, ct);
        var clientCodes = await GetAllClientCodesAsync(ct);

        if (kycReplaced)
        {
            await notificationService.NotifyCustomerEditedAsync(
                reloaded.Id,
                reloaded.Name,
                clientCodes.GetValueOrDefault(reloaded.Id),
                currentUser.Name,
                new[] { "KYC Document" },
                reloaded.EngagementManagerId,
                reloaded.EngagementManager,
                reloaded.SalesManagerId,
                reloaded.SalesManager,
                ct);
        }

        if (activityLogs is not null)
        {
            await activityLogs.LogAsync(
                AuditModuleNames.Customers,
                "Customer KYC",
                reloaded.Id.ToString(),
                reloaded.Name,
                AuditActionNames.Updated,
                $"{(kycReplaced ? "Replaced" : "Uploaded")} KYC document '{reloaded.KycDocumentName}' for customer {reloaded.Name}.",
                ct);
        }

        return MapToDto(reloaded, clientCodes.GetValueOrDefault(reloaded.Id));
    }

    public async Task<(string ClientName, string? KycName, string? KycPath)?> GetClientKycRefAsync(Guid id, CancellationToken ct = default)
    {
        var client = await (await BuildScopedQueryAsync(ct))
            .Where(c => c.Id == id)
            .Select(c => new { c.Name, c.KycDocumentName, c.KycDocumentPath })
            .FirstOrDefaultAsync(ct);
        if (client is null) return null;
        return (client.Name, client.KycDocumentName, client.KycDocumentPath);
    }

    public async Task<ClientDto?> SetSubVentureKycAsync(Guid clientId, Guid subVentureId, string fileName, string relativePath, CancellationToken ct = default)
    {
        // Scope through the parent client so role-based visibility still applies.
        var client = await (await BuildScopedQueryAsync(ct)).FirstOrDefaultAsync(c => c.Id == clientId, ct);
        if (client is null) return null;

        var sv = await db.SubVentures.FirstOrDefaultAsync(s => s.Id == subVentureId && s.ClientId == clientId, ct);
        if (sv is null) return null;
        var nextName = string.IsNullOrWhiteSpace(fileName) ? sv.KycDocumentName : fileName.Trim();
        var nextPath = string.IsNullOrWhiteSpace(relativePath) ? sv.KycDocumentPath : relativePath.Trim();
        var kycReplaced = IsKycReplacement(sv.KycDocumentName, sv.KycDocumentPath, nextName, nextPath);
        sv.KycDocumentName = nextName;
        sv.KycDocumentPath = nextPath;
        await db.SaveChangesAsync(ct);

        var reloaded = await LoadClientGraphAsync(clientId, ct);
        var clientCodes = await GetAllClientCodesAsync(ct);

        if (kycReplaced)
        {
            await notificationService.NotifySubVentureEditedAsync(
                reloaded.Id,
                reloaded.Name,
                sv.Id,
                sv.Name,
                sv.SubVentureCode,
                currentUser.Name,
                new[] { "KYC Document" },
                reloaded.EngagementManagerId,
                reloaded.EngagementManager,
                reloaded.SalesManagerId,
                reloaded.SalesManager,
                ct);
        }

        if (activityLogs is not null)
        {
            await activityLogs.LogAsync(
                AuditModuleNames.Customers,
                "Sub-Venture KYC",
                reloaded.Id.ToString(),
                $"{reloaded.Name} — {sv.Name}",
                AuditActionNames.Updated,
                $"{(kycReplaced ? "Replaced" : "Uploaded")} KYC document '{sv.KycDocumentName}' for sub-venture {sv.Name}.",
                ct);
        }

        return MapToDto(reloaded, clientCodes.GetValueOrDefault(reloaded.Id));
    }

    public async Task<(string ClientName, string SubVentureName, string? KycName, string? KycPath)?> GetSubVentureKycRefAsync(Guid clientId, Guid subVentureId, CancellationToken ct = default)
    {
        var client = await (await BuildScopedQueryAsync(ct))
            .Where(c => c.Id == clientId)
            .Select(c => new { c.Name })
            .FirstOrDefaultAsync(ct);
        if (client is null) return null;

        var sv = await db.SubVentures
            .Where(s => s.Id == subVentureId && s.ClientId == clientId)
            .Select(s => new { s.Name, s.KycDocumentName, s.KycDocumentPath })
            .FirstOrDefaultAsync(ct);
        if (sv is null) return null;

        return (client.Name, sv.Name, sv.KycDocumentName, sv.KycDocumentPath);
    }
    private static bool IsKycReplacement(string? previousName, string? previousPath, string? nextName, string? nextPath)
    {
        var hadDocument = !string.IsNullOrWhiteSpace(previousName) || !string.IsNullOrWhiteSpace(previousPath);
        if (!hadDocument) return false;
        return !string.Equals(previousName?.Trim(), nextName?.Trim(), StringComparison.Ordinal)
            || !string.Equals(previousPath?.Trim(), nextPath?.Trim(), StringComparison.Ordinal);
    }


    private static string? NormalizeManagerName(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeBillingMedium(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ManagerDisplay(string? stored, Employee? employee)
    {
        if (!string.IsNullOrWhiteSpace(stored)) return stored.Trim();
        if (employee is null) return null;
        var formatted = $"{employee.FirstName} {employee.LastName}".Trim();
        return string.IsNullOrWhiteSpace(formatted) ? null : formatted;
    }

    private static ClientDto MapToDto(Client c, string? clientCode = null) => new(
        c.Id,
        c.Name,
        c.IndustryRef?.Name ?? c.Industry,
        c.Logo,
        c.ContactEmail,
        c.ClientType == ClientType.Old ? "OLD" : "NEW",
        c.Status.ToString(),
        ManagerDisplay(c.EngagementManager, c.EngagementManagerRef),
        ManagerDisplay(c.SalesManager, c.SalesManagerRef),
        c.GroupSpocName ?? c.ContactName,
        c.GroupSpocContact ?? c.ContactPhone,
        c.ContactDesignation,
        c.ContactType,
        c.CityRef?.Name ?? c.City,
        c.CountryRef?.Name ?? c.Country,
        c.BusinessType,
        c.BillingMedium,
        c.GroupSpocName,
        c.GroupSpocContact,
        c.Notes,
        c.KycDocumentName,
        c.KycDocumentPath,
        c.SubVentures.Select(s => new SubVentureDto(
            s.Id,
            s.Name,
            s.Contacts.Select(x => new ClientContactDto(x.Name, x.Email, x.Phone, x.Designation, x.ContactType, x.Country, x.PhoneCode)).ToList(),
            s.Notes,
            s.KycDocumentName,
            s.KycDocumentPath,
            s.SubVentureCode)).ToList(),
        c.Contacts.Select(x => new ClientContactDto(x.Name, x.Email, x.Phone, x.Designation, x.ContactType, x.Country, x.PhoneCode)).ToList(),
        c.CustomerSince,
        c.CreatedAtUtc,
        c.ClientCode ?? clientCode,
        c.GroupSpocPhoneCode,
        c.CreatedByName);

    /// <summary>
    /// Rewrites an existing project name when its customer and/or sub-venture is renamed,
    /// preserving the trailing <c>_{Descriptor}_{Count}</c> (or custom) suffix.
    /// Returns <see langword="null"/> when the project name does not match the old customer/sub-venture naming pattern.
    /// </summary>
    public static string? RewriteProjectNameForRename(
        string? currentProjectName,
        string oldClientName,
        string newClientName,
        string? oldSubVentureName,
        string? newSubVentureName)
    {
        if (string.IsNullOrWhiteSpace(currentProjectName)) return null;

        var current = currentProjectName.Trim();
        var oldClient = (oldClientName ?? string.Empty).Trim();
        var newClient = (newClientName ?? string.Empty).Trim();
        var oldSv = string.IsNullOrWhiteSpace(oldSubVentureName) ? null : oldSubVentureName.Trim();
        var newSv = string.IsNullOrWhiteSpace(newSubVentureName) ? null : newSubVentureName.Trim();

        var clientChanged = !string.Equals(oldClient, newClient, StringComparison.Ordinal);
        var svChanged = oldSv is not null && newSv is not null && !string.Equals(oldSv, newSv, StringComparison.Ordinal);
        if (!clientChanged && !svChanged) return null;

        // 1. Standard "{OldClient}({OldSubVenture})..." prefix
        if (!string.IsNullOrEmpty(oldClient) && !string.IsNullOrEmpty(oldSv))
        {
            var oldPrefix = $"{oldClient}({oldSv})";
            if (current.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase) &&
                (current.Length == oldPrefix.Length || current[oldPrefix.Length] == '_'))
            {
                var nextPrefix = !string.IsNullOrEmpty(newSv) ? $"{newClient}({newSv})" : newClient;
                return nextPrefix + current[oldPrefix.Length..];
            }
        }

        // 2. Sub-venture renamed inside "(OldSubVenture)_..." even if client prefix differed earlier
        if (svChanged && oldSv is not null && newSv is not null)
        {
            var tokenWithUnderscore = $"({oldSv})_";
            var idx = current.IndexOf(tokenWithUnderscore, StringComparison.OrdinalIgnoreCase);
            if (idx < 0 && current.EndsWith($"({oldSv})", StringComparison.OrdinalIgnoreCase))
            {
                idx = current.Length - $"({oldSv})".Length;
            }

            if (idx >= 0)
            {
                var prefixPart = current[..idx];
                if (clientChanged && !string.IsNullOrEmpty(oldClient) &&
                    string.Equals(prefixPart.Trim(), oldClient, StringComparison.OrdinalIgnoreCase))
                {
                    prefixPart = newClient;
                }

                var suffixPart = current[(idx + oldSv.Length + 2)..];
                return $"{prefixPart}({newSv}){suffixPart}";
            }
        }

        // 3. Client renamed on "{OldClient}(...)_..." or "{OldClient}_..."
        if (clientChanged && !string.IsNullOrEmpty(oldClient))
        {
            if (current.StartsWith($"{oldClient}(", StringComparison.OrdinalIgnoreCase) ||
                current.StartsWith($"{oldClient}_", StringComparison.OrdinalIgnoreCase))
            {
                return newClient + current[oldClient.Length..];
            }

            if (string.Equals(current, oldClient, StringComparison.OrdinalIgnoreCase))
            {
                return newClient;
            }
        }

        return null;
    }

    private async Task<int> CascadeRenameToProjectsAsync(
        Client client,
        string previousClientName,
        IReadOnlyDictionary<Guid, (string OldName, string NewName)> renamedSubVentures,
        CancellationToken ct)
    {
        var clientRenamed = !string.Equals(previousClientName, client.Name, StringComparison.Ordinal);
        if (!clientRenamed && renamedSubVentures.Count == 0)
            return 0;

        var projects = await db.Projects
            .Include(p => p.SubVenture)
            .Where(p => p.ClientId == client.Id)
            .ToListAsync(ct);

        var renamedProjects = new List<(Guid Id, string ProjectCode, string? WbsId, string OldName, string NewName)>();
        var now = DateTime.UtcNow;

        foreach (var project in projects)
        {
            string? oldSvName = null;
            string? newSvName = null;
            if (project.SubVentureId is Guid svId)
            {
                if (renamedSubVentures.TryGetValue(svId, out var svPair))
                {
                    oldSvName = svPair.OldName;
                    newSvName = svPair.NewName;
                }
                else
                {
                    oldSvName = project.SubVenture?.Name;
                    newSvName = oldSvName;
                }
            }

            var rewritten = RewriteProjectNameForRename(
                project.Name,
                previousClientName,
                client.Name,
                oldSvName,
                newSvName);

            if (rewritten is null || string.Equals(project.Name, rewritten, StringComparison.Ordinal))
                continue;

            if (rewritten.Length > 255)
            {
                throw new ConflictException(
                    $"Renaming would make project '{project.ProjectCode}' exceed the 255-character name limit.");
            }

            renamedProjects.Add((project.Id, project.ProjectCode, project.WbsId, project.Name, rewritten));
            project.Name = rewritten;
            project.UpdatedAtUtc = now;
            project.UpdatedBy = currentUser.UserId;
        }

        if (renamedProjects.Count > 0)
        {
            await db.SaveChangesAsync(ct);

            foreach (var rp in renamedProjects)
            {
                await db.ProjectAdditionalRequirements
                    .Where(r => r.ProjectId == rp.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(r => r.ProjectName, rp.NewName)
                        .SetProperty(r => r.ClientName, client.Name)
                        .SetProperty(r => r.UpdatedAtUtc, now), ct);

                await db.ProjectIssues
                    .Where(i => i.ProjectId == rp.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(i => i.ProjectName, rp.NewName)
                        .SetProperty(i => i.UpdatedAtUtc, now), ct);

                await db.ProjectServiceEscalations
                    .Where(e => e.ProjectId == rp.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(e => e.ProjectName, rp.NewName)
                        .SetProperty(e => e.CustomerName, client.Name)
                        .SetProperty(e => e.UpdatedAtUtc, now), ct);

                await db.BucketTasks
                    .Where(b => b.ProjectId == rp.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(b => b.ProjectName, rp.NewName)
                        .SetProperty(b => b.UpdatedAtUtc, now), ct);

                await db.ActionNotifications
                    .Where(n => n.ProjectId == rp.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(n => n.ProjectName, rp.NewName)
                        .SetProperty(n => n.UpdatedAtUtc, now), ct);

                var projectIdStr = rp.Id.ToString();
                await db.TimesheetEntries
                    .Where(t =>
                        t.ProjectName == rp.OldName &&
                        (t.ProjectKey == projectIdStr ||
                         t.ProjectKey == rp.ProjectCode ||
                         (rp.WbsId != null && t.ProjectKey == rp.WbsId)))
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.ProjectName, rp.NewName)
                        .SetProperty(t => t.UpdatedAtUtc, now), ct);
            }
        }

        if (clientRenamed)
        {
            await db.ClientManagerChangeRequests
                .Where(r => r.ClientId == client.Id && r.ClientName != client.Name)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.ClientName, client.Name)
                    .SetProperty(r => r.UpdatedAtUtc, now), ct);
        }

        if (clientRenamed && projects.Count > 0)
        {
            var allProjectIds = projects.Select(p => p.Id).ToList();
            await db.ProjectAdditionalRequirements
                .Where(r => allProjectIds.Contains(r.ProjectId) && r.ClientName != client.Name)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.ClientName, client.Name)
                    .SetProperty(r => r.UpdatedAtUtc, now), ct);

            await db.ProjectServiceEscalations
                .Where(e => allProjectIds.Contains(e.ProjectId) && e.CustomerName != client.Name)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.CustomerName, client.Name)
                    .SetProperty(e => e.UpdatedAtUtc, now), ct);
        }

        var activeDrafts = await db.ProjectDrafts
            .Where(d => d.ClientId == client.Id && d.Status == "active")
            .ToListAsync(ct);

        if (activeDrafts.Count > 0)
        {
            var draftChanged = false;
            foreach (var draft in activeDrafts)
            {
                if (clientRenamed && !string.Equals(draft.ClientName, client.Name, StringComparison.Ordinal))
                {
                    draft.ClientName = client.Name;
                    draftChanged = true;
                }

                string? rewrittenDraftName = null;
                foreach (var svPair in renamedSubVentures.Values)
                {
                    rewrittenDraftName = RewriteProjectNameForRename(
                        draft.ProjectName,
                        previousClientName,
                        client.Name,
                        svPair.OldName,
                        svPair.NewName);
                    if (rewrittenDraftName is not null) break;
                }

                if (rewrittenDraftName is null && clientRenamed)
                {
                    rewrittenDraftName = RewriteProjectNameForRename(
                        draft.ProjectName,
                        previousClientName,
                        client.Name,
                        null,
                        null);
                }

                if (rewrittenDraftName is not null &&
                    !string.Equals(draft.ProjectName, rewrittenDraftName, StringComparison.Ordinal))
                {
                    draft.ProjectName = rewrittenDraftName;
                    draftChanged = true;
                }
            }

            if (draftChanged)
            {
                await db.SaveChangesAsync(ct);
            }
        }

        return renamedProjects.Count;
    }

    internal static string NormalizeClientNameKey(string name) =>
        name.Trim().ToLowerInvariant();

    private async Task EnsureUniqueClientNameAsync(
        string trimmedName,
        Guid? excludeClientId,
        bool acquireLock,
        CancellationToken ct)
    {
        var normalized = NormalizeClientNameKey(trimmedName);
        if (acquireLock && db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_xact_lock(hashtext('client_name_' || {0}));",
                [normalized],
                ct);
        }

        var duplicateName = await db.Clients.AnyAsync(
            c => (excludeClientId == null || c.Id != excludeClientId.Value) &&
                 c.Name.Trim().ToLower() == normalized,
            ct);
        if (duplicateName)
            throw new ConflictException($"A customer named '{trimmedName}' already exists.");
    }

    private async Task SaveClientChangesAsync(string customerName, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsClientNameUniqueViolation(ex))
        {
            throw new ConflictException($"A customer named '{customerName}' already exists.");
        }
    }

    private static bool IsClientNameUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg &&
        string.Equals(pg.ConstraintName, "IX_tbl_clients_Name_UniqueActive", StringComparison.OrdinalIgnoreCase);

    private static DateOnly TodayIst()
    {
        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        }

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
    }
}

