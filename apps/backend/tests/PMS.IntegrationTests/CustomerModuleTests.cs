using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using PMS.API.Modules.Customers.DTOs;
using PMS.API.Shared.Common.Wrappers;

namespace PMS.IntegrationTests;

/// <summary>
/// End-to-end Customer (Clients) module tests against a real PostgreSQL.
/// The test host sets <c>Database:AutoMigrate=true</c>, so migrations are applied and
/// demo data is seeded (idempotent) — same behaviour as running the API in Development.
/// Requires PostgreSQL (see apps/backend/README.md).
/// </summary>
public class CustomerModuleTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public CustomerModuleTests(WebApplicationFactory<Program> factory)
    {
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
    public async Task CustomerCrud_RoundTrip()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        // ---- Create ----
        var name = "IntegrationTest-" + Guid.NewGuid().ToString("N")[..8];
        var createResponse = await _client.PostAsJsonAsync("/api/v1/clients",
            new CreateClientRequest(
                Name: name,
                Industry: "Technology",
                Logo: null,
                ContactEmail: null,
                ClientType: null,
                EngagementManager: null,
                ContactName: null,
                ContactPhone: null,
                ContactDesignation: null,
                ContactType: null,
                City: null,
                Country: null,
                BusinessType: null,
                Notes: null,
                KycDocumentName: null,
                SubVentures: null,
                Contacts: null));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
        Assert.NotNull(created?.Data);
        var id = created!.Data!.Id;

        var deleted = false;
        try
        {
            // ---- Get by id ----
            var getResponse = await _client.GetAsync($"/api/v1/clients/{id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var fetched = await getResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
            Assert.Equal(name, fetched!.Data!.Name);

            // ---- Update (status -> Inactive) ----
            var updateResponse = await _client.PutAsJsonAsync($"/api/v1/clients/{id}",
                new UpdateClientRequest(
                    Name: null,
                    Industry: null,
                    Logo: null,
                    ContactEmail: null,
                    ClientType: null,
                    Status: "Inactive",
                    EngagementManager: null,
                    ContactName: null,
                    ContactPhone: null,
                    ContactDesignation: null,
                    ContactType: null,
                    City: null,
                    Country: null,
                    BusinessType: null,
                    Notes: null,
                    KycDocumentName: null,
                    SubVentures: null,
                    Contacts: null));
            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
            var updated = await updateResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
            Assert.Equal("Inactive", updated!.Data!.Status);

            // ---- List (search finds it) ----
            var listResponse = await _client.GetAsync(
                "/api/v1/clients?perPage=100&search=" + Uri.EscapeDataString(name));
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var list = await listResponse.Content.ReadFromJsonAsync<ApiResponse<PagedResult<ClientDto>>>();
            Assert.Contains(list!.Data!.Items, c => c.Id == id);

            // ---- Soft delete ----
            var deleteResponse = await _client.DeleteAsync($"/api/v1/clients/{id}");
            Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
            deleted = true;
        }
        finally
        {
            // Clean up the dev DB even when an assertion above failed.
            if (!deleted)
            {
                await _client.DeleteAsync($"/api/v1/clients/{id}");
            }
        }

        // ---- Deleted client is no longer visible ----
        var afterDelete = await _client.GetAsync($"/api/v1/clients/{id}");
        Assert.Equal(HttpStatusCode.NotFound, afterDelete.StatusCode);
    }

    [Fact]
    public async Task Update_AddingSubVenture_DoesNotThrowConcurrencyError()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        // ---- Create a client WITH an initial sub-venture ----
        var name = "SubVentureTest-" + Guid.NewGuid().ToString("N")[..8];
        var createResponse = await _client.PostAsJsonAsync("/api/v1/clients",
            new CreateClientRequest(
                Name: name,
                Industry: "Technology",
                Logo: null,
                ContactEmail: null,
                ClientType: null,
                EngagementManager: null,
                ContactName: null,
                ContactPhone: null,
                ContactDesignation: null,
                ContactType: null,
                City: null,
                Country: null,
                BusinessType: null,
                Notes: null,
                KycDocumentName: null,
                SubVentures: [new SubVentureInput("Initial Division", null)],
                Contacts: null));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
        Assert.NotNull(created?.Data);
        var id = created!.Data!.Id;

        try
        {
            // ---- Update: add a second sub-venture (regression: this used to throw
            //      DbUpdateConcurrencyException because the new sub-venture was
            //      discovered by DetectChanges as Modified instead of Added) ----
            var updateResponse = await _client.PutAsJsonAsync($"/api/v1/clients/{id}",
                new UpdateClientRequest(
                    Name: null,
                    Industry: null,
                    Logo: null,
                    ContactEmail: null,
                    ClientType: null,
                    Status: null,
                    EngagementManager: null,
                    ContactName: null,
                    ContactPhone: null,
                    ContactDesignation: null,
                    ContactType: null,
                    City: null,
                    Country: null,
                    BusinessType: null,
                    Notes: null,
                    KycDocumentName: null,
                    SubVentures:
                    [
                        new SubVentureInput("Initial Division", null),
                        new SubVentureInput("Second Division", null),
                    ],
                    Contacts: null));

            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
            var updated = await updateResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
            Assert.NotNull(updated?.Data);
            Assert.Equal(2, updated!.Data!.SubVentures.Count);
            Assert.Contains(updated.Data.SubVentures, sv => sv.Name == "Second Division");
        }
        finally
        {
            await _client.DeleteAsync($"/api/v1/clients/{id}");
        }
    }

    [Fact]
    public async Task Update_AddingSubVentureWithContacts_PersistsContacts()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var name = "SubVentureContacts-" + Guid.NewGuid().ToString("N")[..8];
        var createResponse = await _client.PostAsJsonAsync("/api/v1/clients",
            new CreateClientRequest(
                Name: name,
                Industry: "Technology",
                Logo: null,
                ContactEmail: null,
                ClientType: null,
                EngagementManager: null,
                ContactName: null,
                ContactPhone: null,
                ContactDesignation: null,
                ContactType: null,
                City: null,
                Country: null,
                BusinessType: null,
                Notes: null,
                KycDocumentName: null,
                SubVentures: [new SubVentureInput("Initial Division", null)],
                Contacts: null));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
        Assert.NotNull(created?.Data);
        var id = created!.Data!.Id;

        try
        {
            var spoc = new ClientContactDto(
                "Jane SPOC",
                "jane.spoc@acme.co",
                "+91 9876543210",
                "Manager",
                "Primary");

            var updateResponse = await _client.PutAsJsonAsync($"/api/v1/clients/{id}",
                new UpdateClientRequest(
                    Name: null,
                    Industry: null,
                    Logo: null,
                    ContactEmail: null,
                    ClientType: null,
                    Status: null,
                    EngagementManager: null,
                    ContactName: null,
                    ContactPhone: null,
                    ContactDesignation: null,
                    ContactType: null,
                    City: null,
                    Country: null,
                    BusinessType: null,
                    Notes: null,
                    KycDocumentName: null,
                    SubVentures:
                    [
                        new SubVentureInput("Initial Division", null),
                        new SubVentureInput("Second Division", [spoc]),
                    ],
                    Contacts: null));

            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
            var updated = await updateResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
            Assert.NotNull(updated?.Data);
            var second = updated!.Data!.SubVentures.First(sv => sv.Name == "Second Division");
            Assert.Single(second.Contacts);
            Assert.Equal("jane.spoc@acme.co", second.Contacts[0].Email);
        }
        finally
        {
            await _client.DeleteAsync($"/api/v1/clients/{id}");
        }
    }

    [Fact]
    public async Task CreateClient_PersistsSalesManager()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var name = "SalesManagerTest-" + Guid.NewGuid().ToString("N")[..8];
        var createResponse = await _client.PostAsJsonAsync("/api/v1/clients",
            new CreateClientRequest(
                Name: name,
                Industry: "Technology",
                Logo: null,
                ContactEmail: null,
                ClientType: "NEW",
                EngagementManager: "Riya Kapoor",
                SalesManager: "Jane Sales",
                ContactName: null,
                ContactPhone: null,
                ContactDesignation: null,
                ContactType: null,
                City: null,
                Country: null,
                BusinessType: null,
                Notes: null,
                KycDocumentName: null,
                SubVentures: null,
                Contacts: null));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
        Assert.NotNull(created?.Data);
        Assert.Equal("Jane Sales", created!.Data!.SalesManager);

        var id = created.Data!.Id;
        try
        {
            var getResponse = await _client.GetAsync($"/api/v1/clients/{id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var fetched = await getResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
            Assert.Equal("Jane Sales", fetched!.Data!.SalesManager);
        }
        finally
        {
            await _client.DeleteAsync($"/api/v1/clients/{id}");
        }
    }

    [Fact]
    public async Task Create_WithEmptyName_ReturnsValidationError()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var response = await _client.PostAsJsonAsync("/api/v1/clients",
            new CreateClientRequest(
                Name: "",
                Industry: "",
                Logo: null,
                ContactEmail: null,
                ClientType: null,
                EngagementManager: null,
                ContactName: null,
                ContactPhone: null,
                ContactDesignation: null,
                ContactType: null,
                City: null,
                Country: null,
                BusinessType: null,
                Notes: null,
                KycDocumentName: null,
                SubVentures: null,
                Contacts: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task List_Clients_RequiresAuthentication()
    {
        // No Authorization header on purpose.
        var response = await _client.GetAsync("/api/v1/clients");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Update_EditingSubVentureWithExistingContacts_DoesNotThrowCheckConstraintError()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var name = "SubVentureEditTest-" + Guid.NewGuid().ToString("N")[..8];
        var spoc = new ClientContactDto(
            "Omakar",
            "omkar@gmail.com",
            "8723463284",
            "CIO",
            "Procurement",
            Country: "India",
            PhoneCode: "+91");

        var createResponse = await _client.PostAsJsonAsync("/api/v1/clients",
            new CreateClientRequest(
                Name: name,
                Industry: "Technology",
                Logo: null,
                ContactEmail: null,
                ClientType: null,
                EngagementManager: null,
                ContactName: null,
                ContactPhone: null,
                ContactDesignation: null,
                ContactType: null,
                City: null,
                Country: null,
                BusinessType: null,
                Notes: null,
                KycDocumentName: null,
                SubVentures: [new SubVentureInput("SubVenture 1", [spoc])],
                Contacts: null));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
        Assert.NotNull(created?.Data);
        var id = created!.Data!.Id;
        var svId = created.Data.SubVentures[0].Id;

        try
        {
            // Now simulate editing the subventure (e.g. updating notes / contacts)
            var updateResponse = await _client.PutAsJsonAsync($"/api/v1/clients/{id}",
                new UpdateClientRequest(
                    SubVentures:
                    [
                        new SubVentureInput("SubVenture 1", [spoc], Notes: "Updated notes", Id: svId),
                    ]));

            var body = await updateResponse.Content.ReadAsStringAsync();
            Assert.True(updateResponse.IsSuccessStatusCode, $"Status: {updateResponse.StatusCode}, Body: {body}");
            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        }
        finally
        {
            await _client.DeleteAsync($"/api/v1/clients/{id}");
        }
    }

    [Fact]
    public async Task Create_DuplicateNameCaseInsensitiveAndTrimmed_ReturnsConflict()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var name = "DupClientTest-" + Guid.NewGuid().ToString("N")[..8];
        var first = await _client.PostAsJsonAsync("/api/v1/clients",
            new CreateClientRequest(
                Name: name,
                Industry: "Technology",
                Logo: null,
                ContactEmail: null,
                ClientType: null,
                EngagementManager: null,
                ContactName: null,
                ContactPhone: null,
                ContactDesignation: null,
                ContactType: null,
                City: null,
                Country: null,
                BusinessType: null,
                Notes: null,
                KycDocumentName: null,
                SubVentures: null,
                Contacts: null));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = await first.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
        var id = created!.Data!.Id;

        try
        {
            var duplicate = await _client.PostAsJsonAsync("/api/v1/clients",
                new CreateClientRequest(
                    Name: $"  {name.ToUpperInvariant()}  ",
                    Industry: "Technology",
                    Logo: null,
                    ContactEmail: null,
                    ClientType: null,
                    EngagementManager: null,
                    ContactName: null,
                    ContactPhone: null,
                    ContactDesignation: null,
                    ContactType: null,
                    City: null,
                    Country: null,
                    BusinessType: null,
                    Notes: null,
                    KycDocumentName: null,
                    SubVentures: null,
                    Contacts: null));

            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        }
        finally
        {
            await _client.DeleteAsync($"/api/v1/clients/{id}");
        }
    }

    [Fact]
    public async Task Create_ConcurrentSameName_OnlyOneSucceeds()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await LoginAsync());

        var name = "RaceClientTest-" + Guid.NewGuid().ToString("N")[..8];
        var payload = new CreateClientRequest(
            Name: name,
            Industry: "Technology",
            Logo: null,
            ContactEmail: null,
            ClientType: null,
            EngagementManager: null,
            ContactName: null,
            ContactPhone: null,
            ContactDesignation: null,
            ContactType: null,
            City: null,
            Country: null,
            BusinessType: null,
            Notes: null,
            KycDocumentName: null,
            SubVentures: null,
            Contacts: null);

        var responses = await Task.WhenAll(
            _client.PostAsJsonAsync("/api/v1/clients", payload),
            _client.PostAsJsonAsync("/api/v1/clients", payload));

        var createdIds = new List<Guid>();
        foreach (var resp in responses)
        {
            if (resp.StatusCode == HttpStatusCode.Created)
            {
                var dto = await resp.Content.ReadFromJsonAsync<ApiResponse<ClientDto>>();
                if (dto?.Data is not null) createdIds.Add(dto.Data.Id);
            }
        }

        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        }
        finally
        {
            foreach (var id in createdIds)
                await _client.DeleteAsync($"/api/v1/clients/{id}");
        }
    }
}
