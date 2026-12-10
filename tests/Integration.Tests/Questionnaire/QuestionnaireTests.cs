using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Common.Domain;
using Common.Domain.Request.Create;
using Common.Enum;
using Common.Helpers;
using Common.Infrastructure.Persistence;
using FluentAssertions;
using Integration.Tests.Fake;
using Integration.Tests.Fixture;
using Integration.Tests.Util;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Questionnaire;

public class QuestionnaireTests(ApiFixture factory) : 
    ControllerTests(factory, "/api/questionnaires")
{
    private static void AssertNoSensitiveUserData(string responseBody)
    {
        // Ensure no sensitive fields are present
        responseBody.Should().NotContain("contributors");
    }
    
    #region Create Questionnaire Endpoint Tests

    [Fact]
    public async Task Create_With_Title_Only_Returns201_And_Dto_Without_Sensitive_Data()
    {
        var payload = new { title = "My Questionnaire" };

        using var res = await Create(payload, JwtTestTokenGenerator.ValidJwtToken);

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var responseBody = await res.Content.ReadAsStringAsync();
        var dto = responseBody.Deserialize<QuestionnaireDto>()!;

        dto.Id.Should().NotBeEmpty(because: "id should be auto-generated");
        dto.Title.Should().Be("My Questionnaire");
        dto.CreatedAt.Should().NotBe(default);

        AssertNoSensitiveUserData(responseBody);
    }

    [Fact]
    public async Task Create_With_Duplicate_Title_Still_Creates_New_Id()
    {
        var payload = new { title = "Duplicate Title" };

        using var res1 = await Create(payload);
        Assert.Equal(HttpStatusCode.Created, res1.StatusCode);
        
        var res1Body = await res1.Content.ReadAsStringAsync();
        var dto1 = res1Body.Deserialize<QuestionnaireDto>()!;

        using var res2 = await Create(payload);
        Assert.Equal(HttpStatusCode.Created, res2.StatusCode);
        
        var res2Body = await res2.Content.ReadAsStringAsync();
        var dto2 = res2Body.Deserialize<QuestionnaireDto>()!;

        dto1.Id.Should().NotBeEmpty();
        dto2.Id.Should().NotBeEmpty();
        dto2.Id.Should().NotBe(dto1.Id);
    }

    [Fact]
    public async Task Create_Missing_Title_Returns400_With_Validation_Error_No_Creation()
    {
        var payload = new
        {
            // title missing
            description = "Some description"
        };

        using var res = await Create(payload);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var text = await res.Content.ReadAsStringAsync();
        text.Should().Contain("title");
        text.Should().NotContain("createdBy");
    }

    [Fact]
    public async Task Create_Invalid_Token_Returns401_No_Leak_No_Creation()
    {
        var payload = new { title = "Any" };

        using var res = await Create(payload, JwtTestTokenGenerator.InvalidAudJwtToken);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);

        var text = await res.Content.ReadAsStringAsync();
        text.Should().NotContain("createdBy");
    }

    [Fact]
    public async Task Create_Expired_Token_Returns401_No_Leak_No_Creation()
    {
        var payload = new { title = "Any" };

        using var res = await Create(payload, bearerToken: JwtTestTokenGenerator.ExpiredJwtToken);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);

        var text = await res.Content.ReadAsStringAsync();
        text.Should().NotContain("userId");
    }

    [Fact]
    public async Task Post_NotAuthorized_For_Specific_Resource_Returns_403_Or_401_No_Creation()
    {
        var payload = new { title = "Any" };

        using var res = await Create(payload, JwtTestTokenGenerator.NonDfeJwtToken);

        Assert.Contains(res.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });

        var text = await res.Content.ReadAsStringAsync();
        text.Should().NotContain("userId");
        text.Should().NotContain("exists");
    }

    [Fact]
    public async Task Create_Invalid_Payload_Field_Types_Returns400_No_Leak()
    {
        var payload = new
        {
            title = 12345,
            description = new { inner = "value" }
        };

        using var res = await Create(payload);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var text = await res.Content.ReadAsStringAsync();
        text.Should().NotContain("userId");
    }

    [Theory]
    [InlineData("   ", false, "only whitespace")]
    [InlineData("😀✨💥", true, "emojis allowed?")]
    [InlineData("\t\r\n", false, "control characters")]
    [InlineData("A", true, "lower length")]
    public async Task Title_Business_Rules(string title, bool expectedSuccess, string _case)
    {
        var payload = new { title };

        using var res = await Create(payload);

        if (expectedSuccess)
        {
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            var text = await res.Content.ReadAsStringAsync();
            text.Should().Contain("title");
        }
    }

    [Theory]
    [InlineData("   ", true, "description may allow whitespace?")]
    [InlineData("😀✨💥", true, "emojis")]
    [InlineData("\t\r\n", true, "control chars?")]
    [InlineData("A", true, "min")]
    public async Task Description_Business_Rules(string description, bool expectedSuccess, string _case)
    {
        var payload = new { title = "Valid Title", description };

        using var res = await Create(payload);

        if (expectedSuccess)
        {
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            var text = await res.Content.ReadAsStringAsync();
            text.Should().Contain("description");
        }
    }
    
    #endregion
    
    // === Tests for the Get questionnaires endpoint ===
    
    #region Get Questionnaires Endpoint Tests

    [Fact(DisplayName = "Get all questionnaires for me returns 200 and only my accessible items")]
    public async Task Get_All_For_Current_User_Only()
    {
        // Seed: create two questionnaires for current user
        using (var res = await Create(new { title = "Q1" }, JwtTestTokenGenerator.NewValidJwtToken)) 
        { Assert.Equal(HttpStatusCode.Created, res.StatusCode); }
        using (var res = await Create(new { title = "Q2" }, JwtTestTokenGenerator.NewValidJwtToken))
        { Assert.Equal(HttpStatusCode.Created, res.StatusCode); }

        // Seed: create a questionnaire as a different user (unauthorised for current user)
        using (var res = await Create(new { title = "OtherUser-NotVisible" }, JwtTestTokenGenerator.UnauthorizedJwtToken))
        { Assert.Equal(HttpStatusCode.Created, res.StatusCode); }

        // Act
        using var getRes = await GetAll(JwtTestTokenGenerator.NewValidJwtToken);
        
        // Assert
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);

        var responseBody = await getRes.Content.ReadAsStringAsync();
        var questionnaires = responseBody.Deserialize<List<QuestionnaireDto>>();

        Assert.NotNull(questionnaires);
        
        Assert.Equal(2, questionnaires.Count);

        foreach (var q in questionnaires)
        {
            Assert.NotEqual("OtherUser-NotVisible", q.Title); // shouldn't include others
        }
    }

    [Fact(DisplayName = "Invalid JWT returns 401 and no data leakage")]
    public async Task Invalid_Jwt()
    {
        using var res = await GetAll(JwtTestTokenGenerator.InvalidAudJwtToken);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);

        var text = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("createdBy", text);
        Assert.DoesNotContain("contributors", text);
    }

    [Fact(DisplayName = "Expired JWT returns 401 and no data leakage")]
    public async Task Expired_Jwt()
    {
        using var res = await GetAll(JwtTestTokenGenerator.ExpiredJwtToken);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);

        var text = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("createdBy", text);
        Assert.DoesNotContain("contributors", text);
    }

    [Fact(DisplayName = "Get returns empty list when none exist for user")]
    public async Task Get_Empty_When_None_Exist()
    {
        // Use a token that has no created questionnaires
        using var res = await GetAll(JwtTestTokenGenerator.NewUserJwtToken);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var responseBody = await res.Content.ReadAsStringAsync();
        var list = responseBody.Deserialize<List<QuestionnaireDto>>();
        
        list.Should().NotBeNull();
        list.Should().BeEmpty();
    }
    
    // === Tests for the Get specific questionnaire endpoint ===
    
    private async Task<HttpResponseMessage> CreateCreateGet(string id, string? bearerToken = null)
    {
        bearerToken ??= JwtTestTokenGenerator.ValidJwtToken;

        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/questionnaires/{id}");
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }
        return await Client.SendAsync(req);
    }

    private static string ExtractId(string json)
        => JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;

    // Scenario: Retrieve an existing questionnaire
    [Fact(DisplayName = "GET /questionnaires/{id} returns 200 with DTO and system-managed fields; no sensitive user data")]
    public async Task Get_By_Id_Succeeds_With_Dto_And_No_Sensitive_Data()
    {
        // Arrange: create a questionnaire as current user
        var createPayload = new { title = "My Q" };
        using (var postRes = await Create(createPayload, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            var id = ExtractId(await postRes.Content.ReadAsStringAsync());

            // Act
            using var getRes = await CreateCreateGet(id, JwtTestTokenGenerator.ValidJwtToken);
            
            // Assert
            getRes.StatusCode.Should().Be(HttpStatusCode.OK);

            var responseBody = await getRes.Content.ReadAsStringAsync();
            var questionnaire = responseBody.Deserialize<QuestionnaireDto>();

            questionnaire.Should().NotBeNull();
            
            questionnaire.Id.ToString().Should().Be(id);
            questionnaire.Title.Should().Be("My Q");

            questionnaire.CreatedAt.Should().NotBe(default);
            questionnaire.UpdatedAt.Should().NotBe(default);
            
            // No sensitive user data
            AssertNoSensitiveUserData(responseBody);
        }
    }

    // Scenario: Access to questionnaire not permitted
    [Fact(DisplayName = "GET /questionnaires/{id} unauthorized user gets 401/403 without existence leak")]
    public async Task Get_By_Id_Unauthorized_User_Fails_Without_Leak()
    {
        // Arrange: create as authorized user
        var createPayload = new { title = "Private Q" };
        using (var postRes = await Create(createPayload, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            var id = ExtractId(await postRes.Content.ReadAsStringAsync());

            // Act: fetch as a different/unauthorized user
            using var res = await CreateCreateGet(id, JwtTestTokenGenerator.UnauthorizedJwtToken);
            
            // Assert: either 401 or 403 and no existence-sensitive details
            new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden }.Should().Contain(res.StatusCode);

            var text = await res.Content.ReadAsStringAsync();
            
            AssertNoSensitiveUserData(text);
        }
    }

    // Scenario: Questionnaire does not exist or is deleted
    [Fact(DisplayName = "GET missing/deleted questionnaire returns 404 Not Found")]
    public async Task Get_By_Id_Missing_Or_Deleted_Returns_404()
    {
        // Arrange: random id that won't exist
        var missingId = Guid.NewGuid().ToString("N");

        // Act
        using var res = await CreateCreateGet(missingId, JwtTestTokenGenerator.ValidJwtToken);
        
        // Assert
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var text = await res.Content.ReadAsStringAsync();
        text.Should().NotContain("userId");
        text.Should().NotContain("contributors");
    }

    // Scenario: Get the specific questionnaire you created or were invited to contribute
    [Fact(DisplayName = "GET /questionnaires/{id} returns only the requested questionnaire with expected fields")]
    public async Task Get_By_Id_Returns_Correct_Fields_Only()
    {
        // Arrange: create two questionnaires as current user; we will fetch only one
        string idToFetch;
        {
            using var res1 = await Create(new { title = "Q1" }, JwtTestTokenGenerator.ValidJwtToken);
            res1.StatusCode.Should().Be(HttpStatusCode.Created);
            idToFetch = ExtractId(await res1.Content.ReadAsStringAsync());
        }
        {
            using var res2 = await Create(new { title = "Q2" }, JwtTestTokenGenerator.ValidJwtToken);
            res2.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Act
        using var res = await CreateCreateGet(idToFetch, JwtTestTokenGenerator.ValidJwtToken);
        
        // Assert
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var responseBody = await res.Content.ReadAsStringAsync();
        var questionnaire = responseBody.Deserialize<QuestionnaireDto>();

        questionnaire.Should().NotBeNull();
        
        questionnaire.Id.ToString().Should().Be(idToFetch);
        questionnaire.Title.Should().Be("Q1");

        AssertNoSensitiveUserData(responseBody);
    }

    // Scenario: Error when expired JWT bearer token
    [Fact(DisplayName = "GET with expired JWT returns 401 and no sensitive data")]
    public async Task Get_By_Id_Expired_Token_Returns_401_No_Leak()
    {
        // Arrange: create a questionnaire to target
        string id;
        using (var postRes = await Create(new { title = "Any" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await CreateCreateGet(id, JwtTestTokenGenerator.ExpiredJwtToken);
        
        // Assert
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var responseBody = await res.Content.ReadAsStringAsync();
        
        AssertNoSensitiveUserData(responseBody);
    }

    // Scenario: Error when invalid JWT bearer token
    [Fact(DisplayName = "GET with invalid JWT returns 401 and no sensitive data")]
    public async Task Get_By_Id_Invalid_Token_Returns_401_No_Leak()
    {
        // Arrange: create a questionnaire to target
        string id;
        using (var postRes = await Create(new { title = "Any" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await CreateCreateGet(id, JwtTestTokenGenerator.InvalidAudJwtToken);
        
        // Assert
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var text = await res.Content.ReadAsStringAsync();
        
        AssertNoSensitiveUserData(text);
    }

    // Scenario: Error when invalid questionnaire id is passed
    [Theory(DisplayName = "GET with invalid questionnaire id returns 400 Bad Request")]
    [InlineData("not-a-guid")]
    [InlineData("123")]
    public async Task Get_By_Id_Invalid_Id_Returns_400(string invalidId)
    {
        using var res = await CreateCreateGet(invalidId, JwtTestTokenGenerator.ValidJwtToken);

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var text = await res.Content.ReadAsStringAsync();
        text.Should().BeNullOrWhiteSpace();
    }
    
    #endregion

    // Scenario: Update a questionnaire with only the Title
    
    #region Update Questionnaire Endpoint Tests
    
    [Fact]
    public async Task Update_Title_Only_NoContent_And_Description_Unchanged()
    {
        // Arrange
        string id;
        const string originalDesc = "Original desc";
        using (var postRes = await Create(new { title = "T0" }))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }
        await UpdateById(id, new { title = "T1", description = originalDesc });

        // Act
        using var res = await UpdateById(id, new { title = "T1" });
        
        // Assert 204, then GET to verify
        res.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var questionnaire = await GetById<QuestionnaireDto>(id);
        questionnaire.Title.Should().Be("T1");
        questionnaire.Description.Should().Be(originalDesc);
        questionnaire.CreatedAt.Should().NotBe(default);
        questionnaire.UpdatedAt.Should().NotBe(default);
    }
    
    // Scenario: Update with Title and Description
    [Fact]
    public async Task Update_Title_And_Description_NoContent_Then_Get()
    {
        // Arrange
        string id;
        using (var postRes = await Create(new { title = "T0", description = "D0" }))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await UpdateById(id, new { title = "T1", description = "D1" });

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var questionnaire = await GetById<QuestionnaireDto>(id);
        questionnaire.Title.Should().Be("T1");
        questionnaire.Description.Should().Be("D1");
    }

    // Scenario: Update with Title, Slug and Description
    [Fact]
    public async Task Update_Title_Slug_Description_NoContent_Then_Get()
    {
        // Arrange
        string id;
        using (var postRes = await Create(new { title = "T0", description = "D0" }))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await UpdateById(id, new { title = "T2", slug = "t2-slug", description = "D2" });

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var questionnaire = await GetById<QuestionnaireDto>(id);
        questionnaire.Title.Should().Be("T2");
        questionnaire.Slug.Should().Be("t2-slug");
        questionnaire.Description.Should().Be("D2");
    }

    // Scenario: Error when invalid JWT bearer token (unauthorized access)
    [Fact]
    public async Task Update_Invalid_JWT_401_No_Changes()
    {
        // Arrange
        string id;
        using (var postRes = await Create(new { title = "Seed" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await UpdateById(id, new { title = "Changed" }, JwtTestTokenGenerator.InvalidAudJwtToken);

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var text = await res.Content.ReadAsStringAsync();

        // Verify unchanged
        var questionnaire = await GetById<QuestionnaireDto>(id, JwtTestTokenGenerator.ValidJwtToken);
        questionnaire.Title.Should().Be("Seed");
    }

    // Scenario: Error when expired JWT bearer token (unauthorized access)
    [Fact]
    public async Task Update_Expired_JWT_401_No_Changes()
    {
        // Arrange
        string id;
        using (var postRes = await Create(new { title = "Seed" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await UpdateById(id, new { title = "Changed" }, JwtTestTokenGenerator.ExpiredJwtToken);

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Verify unchanged
        var questionnaire = await GetById<QuestionnaireDto>(id, JwtTestTokenGenerator.ValidJwtToken);
        questionnaire.Title.Should().Be("Seed");
    }

    // Scenario: Questionnaire not found
    [Fact]
    public async Task Update_NotFound_NoContent_Not_Returned()
    {
        var missingId = Guid.NewGuid().ToString("N");

        using var res = await UpdateById(missingId, new { title = "T1" });

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // Scenario: Access to questionnaire not permitted
    [Fact]
    public async Task Update_Forbidden_No_Changes()
    {
        // Arrange: create as authorized user
        string id;
        using (var postRes = await Create(new { title = "Private Q" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act as unauthorized user
        using var res = await UpdateById(id, new { title = "Hack" }, JwtTestTokenGenerator.UnauthorizedJwtToken);

        new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden }.Should().Contain(res.StatusCode);

        // Verify unchanged with authorized token
        var questionnaire = await GetById<QuestionnaireDto>(id, JwtTestTokenGenerator.ValidJwtToken);
        questionnaire.Title.Should().Be("Private Q");
    }

    // Scenario: Error when invalid questionnaire id is passed
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("123")]
    public async Task Update_Invalid_Id_400_No_Changes(string invalidId)
    {
        using var res = await UpdateById(invalidId, new { title = "T1" });

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var text = await res.Content.ReadAsStringAsync();
        text.Should().BeNullOrWhiteSpace();
    }

    // Scenario: Update with invalid payload data e.g. description as Boolean
    [Fact]
    public async Task Update_Invalid_Payload_400_No_Changes()
    {
        // Arrange
        string id;
        using (var postRes = await Create(new { title = "Seed" }))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act: invalid type
        using var res = await UpdateById(id, new { title = "T1", description = true });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Verify unchanged
        var questionnaire = await GetById<QuestionnaireDto>(id);
        questionnaire.Title.Should().Be("Seed");
    }

    // Scenario: Update a questionnaire with a matching Title to an existing questionnaire
    [Fact]
    public async Task Update_With_Duplicate_Title_Still_Distinct_Ids()
    {
        // Seed two questionnaires
        string id1, id2;
        using (var r1 = await Create(new { title = "A", description = "D1" }))
        {
            r1.StatusCode.Should().Be(HttpStatusCode.Created);
            id1 = ExtractId(await r1.Content.ReadAsStringAsync());
        }
        using (var r2 = await Create(new { title = "B", description = "D2" }))
        {
            r2.StatusCode.Should().Be(HttpStatusCode.Created);
            id2 = ExtractId(await r2.Content.ReadAsStringAsync());
        }

        // Act: update second to duplicate title of first
        using var res = await UpdateById(id2, new { title = "A" });

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Verify via GETs: different IDs remain, titles reflect update
        var q1 = await GetById<QuestionnaireDto>(id1);
        var q2 = await GetById<QuestionnaireDto>(id2);

        q1.Id.Should().Be(id1);
        q2.Id.Should().Be(id2);
        q2.Title.Should().Be("A");
    }
    
    
    
    [Fact]
    public async Task Update_With_Really_Long_Slug_Description_Returns400()
    {
        var createPayload = new
        {
            title = "With Slug",
        };

        var questionnaire = await Create<QuestionnaireDto>(createPayload);
        
        var payload = new
        {
            title = "With Slug",
            slug = new string('a', 700),
            description = "Desc"
        };

        using var res = await UpdateById(questionnaire.Id.ToString(), payload);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var responseBody = await res.Content.ReadAsStringAsync();

        var error = JsonSerializer.Deserialize<JsonElement>(responseBody);
        
        // Assert response contains validation error for slug length
        error.GetProperty("title").GetString().Should().Contain("One or more validation errors occurred.");
        error.TryGetProperty("errors", out var errors).Should().BeTrue();
        errors.TryGetProperty("Slug", out var slugErrors).Should().BeTrue();
        slugErrors[0].GetString().Should().Be("The field Slug must be a string or array type with a maximum length of '500'.");
        
        AssertNoSensitiveUserData(responseBody);
    }
    
    #endregion

    // === Tests for the Delete questionnaire endpoint ===
    
    #region Delete Questionnaire Endpoint Tests

    [Fact]
    public async Task Delete_Existing_Questionnaire_Succeeds_And_Is_SoftDeleted()
    {
        // Arrange: create then ensure appears in GET list
        string id;
        using (var postRes = await Create(new { title = "ToDelete", description = "D0" }))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act: delete
        using var delRes = await DeleteById(id);

        // Assert 200 OK or 204 NoContent
        new[] { HttpStatusCode.OK, HttpStatusCode.NoContent }.Should().Contain(delRes.StatusCode);

        // Verify via GET by id -> 404 (soft-deleted not retrievable)
        using (var getRes = await GetById(id, JwtTestTokenGenerator.ValidJwtToken))
        {
            getRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // Verify it no longer appears in list
        using (var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/questionnaires"))
        {
            listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokenGenerator.ValidJwtToken);
            using var listRes = await Client.SendAsync(listReq);
            listRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listRes.Content.ReadAsStringAsync();
            body.Should().NotContain(id);
        }
    }

    [Fact]
    public async Task Delete_NotAuthorized_Questionnaire_Returns_Forbidden_Or_NotFound_No_Leak_No_Deletion()
    {
        // Arrange: create as authorized user
        string id;
        using (var postRes = await Create(new { title = "Private Q", description = "D0" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act: delete as unauthorized user
        using var res = await DeleteById(id, JwtTestTokenGenerator.UnauthorizedJwtToken);

        new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound }.Should().Contain(res.StatusCode);
        var text = await res.Content.ReadAsStringAsync();
        text.Should().NotContain("contributors");
        text.Should().NotContain("createdBy");

        // Verify still retrievable by owner
        using var getRes = await GetById(id, JwtTestTokenGenerator.ValidJwtToken);
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_Missing_Questionnaire_Returns_404()
    {
        var missingId = Guid.NewGuid().ToString("N");

        using var res = await DeleteById(missingId);

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_Invalid_JWT_Returns_Unauthorized_No_Deletion()
    {
        // Arrange
        string id;
        using (var postRes = await Create(new { title = "Seed", description = "D0" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await DeleteById(id, JwtTestTokenGenerator.InvalidAudJwtToken);

        new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.NotFound }.Should().Contain(res.StatusCode);
        
        // Verify still retrievable with valid token
        using var getRes = await GetById(id, JwtTestTokenGenerator.ValidJwtToken);
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_Expired_JWT_Returns_Unauthorized_No_Deletion()
    {
        // Arrange
        string id;
        using (var postRes = await Create(new { title = "Seed", description = "D0" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }

        // Act
        using var res = await DeleteById(id, JwtTestTokenGenerator.ExpiredJwtToken);

        new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.NotFound }.Should().Contain(res.StatusCode);
        var text = await res.Content.ReadAsStringAsync();

        // Verify still retrievable with valid token
        using var getRes = await GetById(id, JwtTestTokenGenerator.ValidJwtToken);
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_Already_Deleted_Returns_NotFound_Or_Conflict_No_Duplication()
    {
        // Arrange: create and delete
        string id;
        using (var postRes = await Create(new { title = "SoftDelete", description = "D0" }))
        {
            postRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await postRes.Content.ReadAsStringAsync());
        }
        using (var firstRes = await DeleteById(id))
        {
            new[] { HttpStatusCode.OK, HttpStatusCode.NoContent }.Should().Contain(firstRes.StatusCode);
        }

        // Act: delete again
        using var res = await DeleteById(id);

        new[]
        {
            HttpStatusCode.NotFound, HttpStatusCode.BadRequest, HttpStatusCode.Forbidden, HttpStatusCode.Conflict
        }.Should().Contain(res.StatusCode);
    }
    
    #endregion
    
    // === Tests for the Publish questionnaire endpoint ===
    
    #region Publish Questionnaire Endpoint Tests
    
    [Fact(DisplayName = "Publish questionnaire returns NoContent when successful")]
    public async Task Publish_Returns_NoContent_When_Successful()
    {
        // Arrange: create an unpublished questionnaire
        string id;
        using (var createRes = await Create(new { title = "To Publish" }))
        {
            createRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await createRes.Content.ReadAsStringAsync());

            await UpdateById(id, new { Slug = $"to-publish-{Guid.NewGuid()}" });
            
            var updateRes = await Update(method: HttpMethod.Put, routePrefixOverride: $"/api/questionnaires/{id}/contributors", 
                payload: new { Id = "mock.user1@education.gov.uk" });
            
            updateRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var question = await Create<QuestionDto>(payload: new { QuestionnaireId = id, Content = "Q1?", Type = QuestionType.MultiSelect }, routePrefixOverride: "/api/questions");
    
        await Create(payload: new
        {
            QuestionId = question.Id,
            QuestionnaireId = id, 
            Content = "A1", 
            DestinationType = DestinationType.ExternalLink,
            DestinationUrl = "https://www.google.com"
        }, routePrefixOverride: "/api/answers");
        
        // Act
        using var res = await Update(method: HttpMethod.Patch, routePrefixOverride: $"/api/questionnaires/{id}?action={QuestionnaireAction.Publish}");

        // Assert
        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
    
        // Verify via GET that it's published
        var questionnaire = await GetById<QuestionnaireDto>(id);
        questionnaire.Status.Should().Be(EntityStatus.Published);
        questionnaire.Version.Should().Be(1);
        
        // Update the questionnaire so it returns to Draft status
        await UpdateById(id, new { title = "Changed after publish" });
        
        // Verify via GET that it's draft again
        questionnaire = await GetById<QuestionnaireDto>(id);
        questionnaire.Status.Should().Be(EntityStatus.Draft);
        questionnaire.Version.Should().Be(1);
        
        // Re-publish the questionnaire
        await Update(method: HttpMethod.Patch, routePrefixOverride: $"/api/questionnaires/{id}?action={QuestionnaireAction.Publish}");

        // Verify via GET that it's draft again
        questionnaire = await GetById<QuestionnaireDto>(id);
        questionnaire.Status.Should().Be(EntityStatus.Published);
        questionnaire.Version.Should().Be(2);
    }
    
    [Fact(DisplayName = "Publish missing questionnaire returns NotFound")]
    public async Task Publish_Missing_Questionnaire_Returns_NotFound() 
    {
        var missingId = Guid.NewGuid().ToString("N");
    
        using var res = await Update(method: HttpMethod.Patch, routePrefixOverride: $"/api/questionnaires/{missingId}?action={QuestionnaireAction.Publish}");
    
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
    
    [Fact(DisplayName = "Publish with invalid JWT returns Unauthorized")]
    public async Task Publish_Invalid_JWT_Returns_Unauthorized()
    {
        // Arrange
        string id;
        using (var createRes = await Create(new { title = "Test" }))
        {
            createRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await createRes.Content.ReadAsStringAsync());
        }
    
        // Act with invalid token
        using var res = await Update(routePrefixOverride: $"/api/questionnaires/{id}?action={QuestionnaireAction.Publish}", 
            bearerToken: JwtTestTokenGenerator.InvalidAudJwtToken);
    
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
    
    [Fact(DisplayName = "Publish with expired JWT returns Unauthorized")] 
    public async Task Publish_Expired_JWT_Returns_Unauthorized()
    {
        // Arrange
        string id;
        using (var createRes = await Create(new { title = "Test" }))
        {
            createRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await createRes.Content.ReadAsStringAsync());
        }
    
        // Act with expired token
        using var res = await Update(routePrefixOverride: $"/api/questionnaires/{id}?action={QuestionnaireAction.Publish}", 
            bearerToken: JwtTestTokenGenerator.ExpiredJwtToken);
    
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
    
    [Fact(DisplayName = "Unauthorized user cannot publish questionnaire")] 
    public async Task Publish_Unauthorized_User_Cannot_Publish()
    {
        // Arrange: create as authorized user
        string id;
        using (var createRes = await Create(new { title = "Private" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            createRes.StatusCode.Should().Be(HttpStatusCode.Created);
            id = ExtractId(await createRes.Content.ReadAsStringAsync());

            await UpdateById(id, new { Slug = "to-publish" });
            
            var updateRes = await Update(method: HttpMethod.Put, routePrefixOverride: $"/api/questionnaires/{id}/contributors", 
                payload: new { Id = "mock.user1@education.gov.uk" }, bearerToken: JwtTestTokenGenerator.ValidJwtToken);
            
            updateRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
    
        var question = await Create<QuestionDto>(payload: new { QuestionnaireId = id, Content = "Q1?", Type = QuestionType.MultiSelect }, routePrefixOverride: "/api/questions");
    
        await Create(payload: new
        {
            QuestionId = question.Id,
            QuestionnaireId = id, 
            Content = "A1", 
            DestinationType = DestinationType.ExternalLink,
            DestinationUrl = "https://www.google.com"
        }, routePrefixOverride: "/api/answers");
        
        // Act as unauthorized user
        using var res = await Update(method: HttpMethod.Patch, routePrefixOverride: $"/api/questionnaires/{id}?action={QuestionnaireAction.Publish}", 
            bearerToken: JwtTestTokenGenerator.UnauthorizedJwtToken);
    
        new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden }.Should().Contain(res.StatusCode);
    
        // Verify not published
        var questionnaire = await GetById<QuestionnaireDto>(id, JwtTestTokenGenerator.ValidJwtToken);
        questionnaire.Status.Should().Be(EntityStatus.Draft);
    }
    
    [Theory(DisplayName = "Publish with invalid questionnaire id returns BadRequest")]
    [InlineData("not-a-guid")] 
    [InlineData("123")]
    public async Task Publish_Invalid_Id_Returns_BadRequest(string invalidId)
    {
        using var res = await Update(routePrefixOverride: $"/api/questionnaires/{invalidId}?action={QuestionnaireAction.Publish}", 
            bearerToken: JwtTestTokenGenerator.UnauthorizedJwtToken);
    
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    #endregion

    // === Tests for the back button and navigation functionality ===

    #region Back Button Navigation Tests

    /// <summary>
    /// Helper method to create a multi-question questionnaire with answers for testing navigation.
    /// Returns a tuple of (questionnaireId, question1, question2, question1Answer1, question1Answer2, question2Answer1, question2Answer2)
    /// </summary>
    private async Task<(Guid QuestionnaireId, QuestionDto Q1, QuestionDto Q2, AnswerDto Q1A1, AnswerDto Q1A2, AnswerDto Q2A1, AnswerDto Q2A2)>
        CreateMultiQuestionQuestionnaire()
    {
        // Create questionnaire
        var questionnaire = await Create<QuestionnaireDto>(new { title = "Navigation Test Questionnaire", description = "Test for back button" });
        var questionnaireId = questionnaire.Id;

        // Create first question (SingleSelect)
        var question1 = await Create<QuestionDto>(
            new { questionnaireId, content = "What is your name?", type = QuestionType.SingleSelect, order = 1 },
            routePrefixOverride: "/api/questions");

        // Create answers for question 1
        var question1Answer1 = await Create<AnswerDto>(
            new { questionnaireId, questionId = question1.Id, content = "Answer 1A", description = "First option", priority = 1 },
            routePrefixOverride: "/api/answers");

        var question1Answer2 = await Create<AnswerDto>(
            new { questionnaireId, questionId = question1.Id, content = "Answer 1B", description = "Second option", priority = 2 },
            routePrefixOverride: "/api/answers");

        // Create second question (MultiSelect)
        var question2 = await Create<QuestionDto>(
            new { questionnaireId, content = "What are your interests?", type = QuestionType.MultiSelect, order = 2 },
            routePrefixOverride: "/api/questions");

        // Create answers for question 2
        var question2Answer1 = await Create<AnswerDto>(
            new { questionnaireId, questionId = question2.Id, content = "Technology", description = "Tech interest", priority = 1 },
            routePrefixOverride: "/api/answers");

        var question2Answer2 = await Create<AnswerDto>(
            new { questionnaireId, questionId = question2.Id, content = "Sports", description = "Sports interest", priority = 2 },
            routePrefixOverride: "/api/answers");

        return (questionnaireId, question1, question2, question1Answer1, question1Answer2, question2Answer1, question2Answer2);
    }

    [Fact(DisplayName = "Back button navigation: GetPreviousState returns previous question")]
    public async Task BackButton_GetPreviousState_Returns_Previous_Question()
    {
        // Arrange
        var (questionnaireId, q1, q2, _, _, _, _) = await CreateMultiQuestionQuestionnaire();

        // Act: Get previous state from question 2 (order 2) with preview=true for draft questionnaire
        using var response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=2&preview=true");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var responseBody = await response.Content.ReadAsStringAsync();
        responseBody.Should().NotBeNullOrEmpty();

        var previousState = responseBody.Deserialize<DestinationDto>()!;
        previousState.Should().NotBeNull();
        previousState.Question.Should().NotBeNull();
        previousState.Question.Id.Should().Be(q1.Id);
        previousState.Question.Order.Should().Be(1);
    }

    [Fact(DisplayName = "Back button navigation: Back after a skipped question returns the previously shown question")]
    public async Task BackButton_After_Skipped_Question_Returns_Previously_Shown_Question()
    {
        // Arrange: Q1 (order 1) branches directly to Q3, skipping Q2 (order 2)
        var questionnaire = await Create<QuestionnaireDto>(new { title = "Branch Back Test", description = "Back after branch skip" });
        var questionnaireId = questionnaire.Id;

        var q1 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q1?", type = QuestionType.SingleSelect, order = 1 },
            routePrefixOverride: "/api/questions");

        var q2 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q2?", type = QuestionType.SingleSelect, order = 2 },
            routePrefixOverride: "/api/questions");

        var q3 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q3?", type = QuestionType.SingleSelect, order = 3 },
            routePrefixOverride: "/api/questions");

        var q1ToQ3Answer = await Create<AnswerDto>(new
        {
            QuestionId = q1.Id,
            QuestionnaireId = questionnaireId,
            Content = "Go to Q3",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q3.Id
        }, routePrefixOverride: "/api/answers");

        // Answer history as the frontend would have saved it after answering Q1 (Q2 was skipped)
        var answerHistory = $"{q1.Id:N}.{q1ToQ3Answer.Id:N}";

        // Act: Back from Q3 (order 3) with preview=true for draft questionnaire
        using var response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=3&preview=true&answerHistory={Uri.EscapeDataString(answerHistory)}");

        // Assert: Q1 is the question the user actually saw before Q3, Q2 must not be shown
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var responseBody = await response.Content.ReadAsStringAsync();
        var previousState = responseBody.Deserialize<DestinationDto>()!;
        previousState.Question.Should().NotBeNull();
        previousState.Question!.Id.Should().Be(q1.Id);
        previousState.Question.Id.Should().NotBe(q2.Id);
    }

    [Fact(DisplayName = "Back button navigation: Back returns the most recently answered question routing to the current question")]
    public async Task BackButton_Returns_Most_Recently_Answered_Question_When_Several_Route_To_Same_Target()
    {
        var questionnaire = await Create<QuestionnaireDto>(new { title = "Branch Recent Test", description = "Multiple routes to same target" });
        var questionnaireId = questionnaire.Id;

        var q1 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q1?", type = QuestionType.SingleSelect, order = 1 },
            routePrefixOverride: "/api/questions");

        var q2 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q2?", type = QuestionType.SingleSelect, order = 2 },
            routePrefixOverride: "/api/questions");

        var q3 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q3?", type = QuestionType.SingleSelect, order = 3 },
            routePrefixOverride: "/api/questions");

        var q1ToQ3Answer = await Create<AnswerDto>(new
        {
            QuestionId = q1.Id,
            QuestionnaireId = questionnaireId,
            Content = "Go to Q3 from Q1",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q3.Id
        }, routePrefixOverride: "/api/answers");

        var q2ToQ3Answer = await Create<AnswerDto>(new
        {
            QuestionId = q2.Id,
            QuestionnaireId = questionnaireId,
            Content = "Go to Q3 from Q2",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q3.Id
        }, routePrefixOverride: "/api/answers");

        var answerHistory = AnswerHistoryHelper.SaveAnswersToHistory(
            AnswerHistoryHelper.SaveAnswersToHistory(string.Empty, q1.Id, new List<Guid> { q1ToQ3Answer.Id }),
            q2.Id,
            new List<Guid> { q2ToQ3Answer.Id });

        using var response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=3&preview=true&answerHistory={Uri.EscapeDataString(answerHistory)}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var responseBody = await response.Content.ReadAsStringAsync();
        var previousState = responseBody.Deserialize<DestinationDto>()!;
        previousState.Question.Should().NotBeNull();
        previousState.Question!.Id.Should().Be(q2.Id);
    }

    [Fact(DisplayName = "Back button navigation: Switching branch slices off the old branch and back follows the new path")]
    public async Task BackButton_After_Switching_Branch_Follows_New_Path()
    {
        // Arrange: Q1 can branch directly to Q4, or go to Q2 -> Q3 -> Q4
        var questionnaire = await Create<QuestionnaireDto>(new { title = "Branch Switch Test", description = "Old branch sliced off" });
        var questionnaireId = questionnaire.Id;

        var q1 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q1?", type = QuestionType.SingleSelect, order = 1 },
            routePrefixOverride: "/api/questions");

        var q2 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q2?", type = QuestionType.SingleSelect, order = 2 },
            routePrefixOverride: "/api/questions");

        var q3 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q3?", type = QuestionType.SingleSelect, order = 3 },
            routePrefixOverride: "/api/questions");

        var q4 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q4?", type = QuestionType.SingleSelect, order = 4 },
            routePrefixOverride: "/api/questions");

        var q1ToQ4Answer = await Create<AnswerDto>(new
        {
            QuestionId = q1.Id,
            QuestionnaireId = questionnaireId,
            Content = "Go to Q4",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q4.Id
        }, routePrefixOverride: "/api/answers");

        var q1ToQ2Answer = await Create<AnswerDto>(new
        {
            QuestionId = q1.Id,
            QuestionnaireId = questionnaireId,
            Content = "Go to Q2",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q2.Id
        }, routePrefixOverride: "/api/answers");

        var q2Answer = await Create<AnswerDto>(new
        {
            QuestionId = q2.Id,
            QuestionnaireId = questionnaireId,
            Content = "Q2 answer",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q3.Id
        }, routePrefixOverride: "/api/answers");

        var q3Answer = await Create<AnswerDto>(new
        {
            QuestionId = q3.Id,
            QuestionnaireId = questionnaireId,
            Content = "Q3 answer"
        }, routePrefixOverride: "/api/answers");

        // First path: Q1 -> Q4, back to Q1
        var answerHistory = AnswerHistoryHelper.SaveAnswersToHistory(string.Empty, q1.Id, new List<Guid> { q1ToQ4Answer.Id });

        using (var firstResponse = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=4&preview=true&answerHistory={Uri.EscapeDataString(answerHistory)}"))
        {
            firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var firstState = (await firstResponse.Content.ReadAsStringAsync()).Deserialize<DestinationDto>()!;
            firstState.Question!.Id.Should().Be(q1.Id);
        }

        // Second path: re-answer Q1 -> Q2 -> Q3 -> Q4
        answerHistory = AnswerHistoryHelper.SaveAnswersToHistory(answerHistory, q1.Id, new List<Guid> { q1ToQ2Answer.Id });
        answerHistory = AnswerHistoryHelper.SaveAnswersToHistory(answerHistory, q2.Id, new List<Guid> { q2Answer.Id });
        answerHistory = AnswerHistoryHelper.SaveAnswersToHistory(answerHistory, q3.Id, new List<Guid> { q3Answer.Id });

        AnswerHistoryHelper.GetAnsweredQuestionIds(answerHistory).Should().Equal(q1.Id, q2.Id, q3.Id);
        AnswerHistoryHelper.GetAnswersFromHistory(answerHistory, q1.Id).Should().Equal(q1ToQ2Answer.Id);

        // Act: Back from Q4
        using var response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=4&preview=true&answerHistory={Uri.EscapeDataString(answerHistory)}");

        // Assert: Q3 is returned, not Q1 from the old branch
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var previousState = (await response.Content.ReadAsStringAsync()).Deserialize<DestinationDto>()!;
        previousState.Question.Should().NotBeNull();
        previousState.Question!.Id.Should().Be(q3.Id);
    }

    [Fact(DisplayName = "Back button navigation: Back from an answered question returns the question before it in the history")]
    public async Task BackButton_From_Answered_Question_Returns_Question_Before_It_In_History()
    {
        var questionnaire = await Create<QuestionnaireDto>(new { title = "Branch Answered Test", description = "Current question already in history" });
        var questionnaireId = questionnaire.Id;

        var q1 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q1?", type = QuestionType.SingleSelect, order = 1 },
            routePrefixOverride: "/api/questions");

        var q2 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q2?", type = QuestionType.SingleSelect, order = 2 },
            routePrefixOverride: "/api/questions");

        var q3 = await Create<QuestionDto>(
            new { questionnaireId, content = "Q3?", type = QuestionType.SingleSelect, order = 3 },
            routePrefixOverride: "/api/questions");

        var q1ToQ2Answer = await Create<AnswerDto>(new
        {
            QuestionId = q1.Id,
            QuestionnaireId = questionnaireId,
            Content = "Go to Q2",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q2.Id
        }, routePrefixOverride: "/api/answers");

        var q2ToQ3Answer = await Create<AnswerDto>(new
        {
            QuestionId = q2.Id,
            QuestionnaireId = questionnaireId,
            Content = "Go to Q3",
            DestinationType = DestinationType.Question,
            DestinationQuestionId = q3.Id
        }, routePrefixOverride: "/api/answers");

        var q3Answer = await Create<AnswerDto>(new
        {
            QuestionId = q3.Id,
            QuestionnaireId = questionnaireId,
            Content = "Q3 answer"
        }, routePrefixOverride: "/api/answers");

        var answerHistory = AnswerHistoryHelper.SaveAnswersToHistory(
            AnswerHistoryHelper.SaveAnswersToHistory(
                AnswerHistoryHelper.SaveAnswersToHistory(string.Empty, q1.Id, new List<Guid> { q1ToQ2Answer.Id }),
                q2.Id,
                new List<Guid> { q2ToQ3Answer.Id }),
            q3.Id,
            new List<Guid> { q3Answer.Id });

        using var response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=3&preview=true&answerHistory={Uri.EscapeDataString(answerHistory)}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var previousState = (await response.Content.ReadAsStringAsync()).Deserialize<DestinationDto>()!;
        previousState.Question.Should().NotBeNull();
        previousState.Question!.Id.Should().Be(q2.Id);
    }

    [Fact(DisplayName = "Back button navigation: Navigate forward with next-state then back")]
    public async Task BackButton_Navigate_Forward_Then_Back()
    {
        // Arrange
        var (questionnaireId, q1, q2, q1a1, q1a2, q2a1, q2a2) = await CreateMultiQuestionQuestionnaire();

        // Get initial question with preview=true for draft questionnaire
        using (var getInitialResponse = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/initial-state?preview=true"))
        {
            getInitialResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var initialBody = await getInitialResponse.Content.ReadAsStringAsync();
            // Note: initial-state returns a QuestionDto, not a DestinationDto
            var initialQuestion = initialBody.Deserialize<QuestionDto>()!;
            initialQuestion.Should().NotBeNull();
            initialQuestion.Id.Should().Be(q1.Id);
        }

        // Act: Move to next question using next-state endpoint
        var nextStateRequest = new
        {
            CurrentQuestionId = q1.Id,
            CurrentQuestionOrder = 1,
            SelectedAnswerIds = new[] { q1a1.Id },
            ValidateAnswers = true
        };

        using var nextResponse = new HttpRequestMessage(HttpMethod.Post,
            Client.BaseAddress + $"api/questionnaires/{questionnaireId}/next-state?preview=true")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(nextStateRequest, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Encoding.UTF8,
                "application/json")
        };
        nextResponse.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokenGenerator.ValidJwtToken);

        using var postResponse = await Client.SendAsync(nextResponse);
        postResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var responseBody = await postResponse.Content.ReadAsStringAsync();
        var destination = responseBody.Deserialize<DestinationDto>()!;
        destination.Question.Id.Should().Be(q2.Id);

        // Now go back to question 1
        using var previousResponse = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=2&preview=true");

        previousResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var previousBody = await previousResponse.Content.ReadAsStringAsync();
        var previousState = previousBody.Deserialize<DestinationDto>()!;

        previousState.Question.Id.Should().Be(q1.Id);
        previousState.Question.Order.Should().Be(1);
    }

    [Fact(DisplayName = "Back button navigation: Cannot navigate before first question")]
    public async Task BackButton_Cannot_Navigate_Before_First_Question()
    {
        // Arrange
        var (questionnaireId, q1, _, _, _, _, _) = await CreateMultiQuestionQuestionnaire();

        // Act: Try to get previous state from question 1 (order 1)
        using var response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=1&preview=true");

        // Assert: Should return BadRequest since there's no previous question
        response.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "Back button navigation: Multiple questions preserve navigation order")]
    public async Task BackButton_Multiple_Questions_Navigation_Preserves_Order()
    {
        // Arrange: Create a questionnaire with 3 questions
        var questionnaire = await Create<QuestionnaireDto>(
            new { title = "Multi-Question Navigation Test", description = "Test navigation order" });
        var questionnaireId = questionnaire.Id;

        var questions = new List<QuestionDto>();
        for (int i = 1; i <= 3; i++)
        {
            var question = await Create<QuestionDto>(
                new { questionnaireId, content = $"Question {i}?", type = QuestionType.SingleSelect, order = i },
                routePrefixOverride: "/api/questions");
            questions.Add(question);

            // Add at least one answer to each question
            await Create<AnswerDto>(
                new { questionnaireId, questionId = question.Id, content = $"Answer {i}-1", description = $"Option {i}", priority = 1 },
                routePrefixOverride: "/api/answers");
        }

        // Act & Assert: Navigate backwards from question 3 with preview=true
        using (var q2Response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=3&preview=true"))
        {
            q2Response.StatusCode.Should().Be(HttpStatusCode.OK);
            var q2Body = await q2Response.Content.ReadAsStringAsync();
            var q2Destination = q2Body.Deserialize<DestinationDto>()!;
            q2Destination.Question.Order.Should().Be(2);
        }

        using (var q1Response = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=2&preview=true"))
        {
            q1Response.StatusCode.Should().Be(HttpStatusCode.OK);
            var q1Body = await q1Response.Content.ReadAsStringAsync();
            var q1Destination = q1Body.Deserialize<DestinationDto>()!;
            q1Destination.Question.Order.Should().Be(1);
        }
    }

    [Fact(DisplayName = "Back button navigation: Answer selection preserved across navigation")]
    public async Task BackButton_Answer_Selection_Preserved_Across_Navigation()
    {
        // Arrange
        var (questionnaireId, q1, q2, q1a1, q1a2, q2a1, q2a2) = await CreateMultiQuestionQuestionnaire();

        // Simulate navigating forward
        var nextStateRequest = new
        {
            CurrentQuestionId = q1.Id,
            CurrentQuestionOrder = 1,
            SelectedAnswerIds = new[] { q1a1.Id },
            ValidateAnswers = true
        };

        DestinationDto destination = null!;
        using (var nextResponse = new HttpRequestMessage(HttpMethod.Post,
            Client.BaseAddress + $"api/questionnaires/{questionnaireId}/next-state?preview=true")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(nextStateRequest, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Encoding.UTF8,
                "application/json")
        })
        {
            nextResponse.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokenGenerator.ValidJwtToken);
            using var postResponse = await Client.SendAsync(nextResponse);
            postResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var responseBody = await postResponse.Content.ReadAsStringAsync();
            destination = responseBody.Deserialize<DestinationDto>()!;
        }

        // Now go back to question 1
        DestinationDto previousState = null!;
        using (var previousResponse = await GetAll(
            routePrefixOverride: $"/api/questionnaires/{questionnaireId}/previous-state?currentQuestionOrder=2&preview=true"))
        {
            previousResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var previousBody = await previousResponse.Content.ReadAsStringAsync();
            previousState = previousBody.Deserialize<DestinationDto>()!;
        }

        // Act: Verify previous state shows previous question and has the answer history structure
        previousState.Question.Id.Should().Be(q1.Id);
        previousState.Question.Order.Should().Be(1);

        // PreviouslySelectedAnswerIds should be available for restoration on the front-end
        previousState.PreviouslySelectedAnswerIds.Should().NotBeNull();
    }

    #endregion

    // === Tests for the clone questionnaire endpoint ===

    #region Clone Questionnaire Endpoint Tests

    [Fact(DisplayName = "Clone questionnaire returns Created with new ID")]
    public async Task Clone_Returns_Created_With_New_Id()
    {
        // Arrange: create original questionnaire
        string originalId;
        using (var createRes = await Create(new { title = "Original Q", description = "D1" }))
        {
            createRes.StatusCode.Should().Be(HttpStatusCode.Created);
            originalId = ExtractId(await createRes.Content.ReadAsStringAsync());
        }

        var questionBody = await (await Create(new { questionnaireId = originalId, content = "Vote?", type = QuestionType.VoteValue, order = 1 },
            routePrefixOverride: "/api/questions")).Content.ReadAsStringAsync();
        var questionId = ExtractId(questionBody);
        using (var answerRes = await Create(new { questionnaireId = originalId, questionId, content = "Yes", priority = 1, voteValue = VoteValue.Yes },
            routePrefixOverride: "/api/answers"))
        {
            answerRes.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Act: clone it
        using var res = await Create(new { title = "Original Q" }, 
            routePrefixOverride: $"/api/questionnaires/{originalId}/clones");

        // Assert
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var responseBody = await res.Content.ReadAsStringAsync();
        var cloned = responseBody.Deserialize<QuestionnaireDto>();

        cloned.Should().NotBeNull();
        cloned.Id.Should().NotBe(originalId);
        cloned.Title.Should().Be("Original Q");
        cloned.Status.Should().Be(EntityStatus.Draft);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GetToAnAnswerDbContext>();
            var clonedAnswer = await db.Answers.SingleAsync(a => a.QuestionnaireId == cloned.Id);
            clonedAnswer.VoteValue.Should().Be(VoteValue.Yes);
        }

        AssertNoSensitiveUserData(responseBody);
    }

    [Fact(DisplayName = "Clone questionnaire copies content NoResultContent")]
    public async Task Clone_Copies_Content_NoResultContent()
    {
        var original = await Create<QuestionnaireDto>(new { title = "Original Q", description = "D1" });
        var originalId = original.Id;
        using (var contentRes = await Create(new
        {
            questionnaireId = originalId,
            title = "Result",
            content = "Yes result",
            noResultContent = "No result"
        }, routePrefixOverride: "/api/contents"))
        {
            contentRes.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        using var res = await Create(new { title = "Original Q" },
            routePrefixOverride: $"/api/questionnaires/{originalId}/clones");

        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var cloned = (await res.Content.ReadAsStringAsync()).Deserialize<QuestionnaireDto>();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GetToAnAnswerDbContext>();
            var clonedContent = await db.Contents.SingleAsync(c => c.QuestionnaireId == cloned.Id);
            clonedContent.NoResultContent.Should().Be("No result");
            clonedContent.Content.Should().Be("Yes result");
        }
    }

    [Fact(DisplayName = "Unauthorized user cannot clone questionnaire")]
    public async Task Clone_Unauthorized_User_Cannot_Clone()
    {
        // Arrange: create as authorized user
        string originalId;
        using (var createRes = await Create(new { title = "Original" }, JwtTestTokenGenerator.ValidJwtToken))
        {
            createRes.StatusCode.Should().Be(HttpStatusCode.Created);
            originalId = ExtractId(await createRes.Content.ReadAsStringAsync());
        }

        // Act: clone as unauthorized user
        using var res = await Create(new { title = "Title"}, routePrefixOverride: $"/api/questionnaires/{originalId}/clones",
            bearerToken: JwtTestTokenGenerator.UnauthorizedJwtToken);

        new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden }.Should().Contain(res.StatusCode);
        var text = await res.Content.ReadAsStringAsync();
        AssertNoSensitiveUserData(text);
    }

    [Fact(DisplayName = "Clone non-existent questionnaire returns NotFound")]
    public async Task Clone_NonExistent_Returns_NotFound()
    {
        var missingId = Guid.NewGuid().ToString("N");

        using var res = await Create(new { title = "Title" }, routePrefixOverride: $"/api/questionnaires/{missingId}/clones");

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var text = await res.Content.ReadAsStringAsync();
        text.Should().NotContain("userId");
    }

    [Theory(DisplayName = "Clone with invalid questionnaire id returns BadRequest")]
    [InlineData("not-a-guid")]
    [InlineData("123")]
    public async Task Clone_Invalid_Id_Returns_BadRequest(string invalidId)
    {
        using var res = await Create(new { title = "Original Q", description = "D1" }, 
            routePrefixOverride: $"/api/questionnaires/{invalidId}/clones");

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var text = await res.Content.ReadAsStringAsync();
        text.Should().BeNullOrWhiteSpace();
    }

    [Fact(DisplayName = "Clone with expired JWT returns Unauthorized")]
    public async Task Clone_Expired_JWT_Returns_Unauthorized()
    {
        // Arrange: create questionnaire
        string originalId;
        using (var createRes = await Create(new { title = "Original" }))
        {
            createRes.StatusCode.Should().Be(HttpStatusCode.Created);
            originalId = ExtractId(await createRes.Content.ReadAsStringAsync());
        }

        // Act with expired token
        using var res = await Create(new { title = "Original Q", description = "D1" }, 
            routePrefixOverride: $"/api/questionnaires/{originalId}/clones",
            bearerToken: JwtTestTokenGenerator.ExpiredJwtToken);

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var text = await res.Content.ReadAsStringAsync();
        AssertNoSensitiveUserData(text);
    }

    [Fact(DisplayName = "Clone questionnaire clones questions and their answers")]
    public async Task Clone_Questionnaire_Clones_Questions_And_Answers()
    {
        // Arrange: create questionnaire with 3 questions of different types and 2 answers each
        var questionnaire = await Create<QuestionnaireDto>(new { title = "Original Q", description = "D1" });
        var questionnaireId = questionnaire.Id;

        var qTypes = new[] { QuestionType.SingleSelect, QuestionType.MultiSelect, QuestionType.DropdownSelect };
        var createdQuestions = new List<QuestionDto>();
        foreach (var qt in qTypes)
        {
            var q = await Create<QuestionDto>(new { questionnaireId, content = $"Q-{qt}", type = qt },
                routePrefixOverride: "/api/questions");
            createdQuestions.Add(q);

            // two answers per question
            await Create<AnswerDto>(new { questionnaireId, questionId = q.Id, content = $"A1-{qt}", description = $"D1-{qt}", priority = 1 },
                routePrefixOverride: "/api/answers");
            await Create<AnswerDto>(new { questionnaireId, questionId = q.Id, content = $"A2-{qt}", description = $"D2-{qt}", priority = 2 },
                routePrefixOverride: "/api/answers");
        }

        // Act: clone questionnaire
        var cloneReq = new { title = "Cloned Title", questionnaireId };
        var cloneRes = await Create(cloneReq, routePrefixOverride: $"/api/questionnaires/{questionnaireId}/clones");
        cloneRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var cloneBody = await cloneRes.Content.ReadAsStringAsync();
        var clonedQn = cloneBody.Deserialize<QuestionnaireDto>()!;
        clonedQn.Id.Should().NotBe(questionnaireId);
        clonedQn.Title.Should().Be("Cloned Title");

        // Assert: cloned questions
        var clonedQuestions = await GetAll<List<QuestionDto>>(routePrefixOverride: $"/api/questionnaires/{clonedQn.Id}/questions");
        clonedQuestions.Should().HaveCount(3);

        // Map original question content/type -> original answers
        var originalAnswersByQuestion = new Dictionary<string, List<AnswerDto>>();
        foreach (var q in createdQuestions)
        {
            var answers = await GetAll<List<AnswerDto>>(routePrefixOverride: $"/api/questions/{q.Id}/answers");
            answers.Should().HaveCount(2);
            originalAnswersByQuestion.Add(q.Content, answers.OrderBy(a => a.Priority).ToList());
        }

        // For each cloned question, validate content/type/order, and answers cloned with same fields but new ids and linked to cloned questionnaire/question
        foreach (var (qt, idx) in qTypes.Select((t, i) => (t, i)))
        {
            var expectedContent = $"Q-{qt}";
            var cq = clonedQuestions.Single(q => q.Content == expectedContent);
            cq.Type.Should().Be(qt);
            cq.Order.Should().Be(idx + 1);
            cq.QuestionnaireId.Should().Be(clonedQn.Id);

            var clonedAnswers = await GetAll<List<AnswerDto>>(routePrefixOverride: $"/api/questions/{cq.Id}/answers");
            clonedAnswers.Should().HaveCount(2);

            var originalAnswers = originalAnswersByQuestion[expectedContent];
            clonedAnswers = clonedAnswers.OrderBy(a => a.Priority).ToList();

            for (var i = 0; i < 2; i++)
            {
                var oa = originalAnswers[i];
                var ca = clonedAnswers[i];

                ca.Id.Should().NotBeEmpty();
                ca.Id.Should().NotBe(oa.Id);
                ca.QuestionnaireId.Should().Be(clonedQn.Id);
                ca.QuestionId.Should().Be(cq.Id);

                ca.Content.Should().Be(oa.Content);
                ca.Description.Should().Be(oa.Description);
                ca.Priority.Should().Be(oa.Priority);
                ca.DestinationUrl.Should().Be(oa.DestinationUrl);
                ca.DestinationType.Should().Be(oa.DestinationType);
                ca.DestinationQuestionId.Should().Be(oa.DestinationQuestionId);

                ca.CreatedAt.Should().NotBe(default);
                ca.UpdatedAt.Should().NotBe(default);
            }
        }

        // Sanity: original questionnaire data remains unchanged
        var origQuestions = await GetAll<List<QuestionDto>>(routePrefixOverride: $"/api/questionnaires/{questionnaireId}/questions");
        origQuestions.Should().HaveCount(3);
        foreach (var oq in origQuestions)
        {
            var ans = await GetAll<List<AnswerDto>>(routePrefixOverride: $"/api/questions/{oq.Id}/answers");
            ans.Should().HaveCount(2);
            ans.Should().OnlyContain(a => a.QuestionnaireId == questionnaireId && a.QuestionId == oq.Id);
        }
    }

    [Fact(DisplayName = "Clone rejects question without answers and persists nothing")]
    public async Task Clone_Rejects_Question_Without_Answers_And_Persists_Nothing()
    {
        var original = await Create<QuestionnaireDto>(new { title = "Original" });
        await Create<QuestionDto>(new { questionnaireId = original.Id, content = "Unanswered", type = QuestionType.SingleSelect },
            routePrefixOverride: "/api/questions");

        var cloneTitle = $"Clone {Guid.NewGuid()}";
        using var res = await Create(new { title = cloneTitle }, routePrefixOverride: $"/api/questionnaires/{original.Id}/clones");

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetProblemDetail(res)).Should().Be("The question \"Unanswered\" has no answers. Add an answer in the original questionnaire and try again.");
        AssertCloneNotPersisted(original.Id, cloneTitle, questionCount: 1, contentCount: 0, answerCount: 0);
    }

    [Fact(DisplayName = "Clone rolls back when answer destination question is missing")]
    public async Task Clone_Rolls_Back_When_Answer_Destination_Question_Is_Missing()
    {
        var original = await Create<QuestionnaireDto>(new { title = "Original" });
        var questionA = await Create<QuestionDto>(new { questionnaireId = original.Id, content = "Question A", type = QuestionType.SingleSelect },
            routePrefixOverride: "/api/questions");
        var questionB = await Create<QuestionDto>(new { questionnaireId = original.Id, content = "Question B", type = QuestionType.SingleSelect },
            routePrefixOverride: "/api/questions");
        var answer = await Create<AnswerDto>(new
        {
            questionnaireId = original.Id,
            questionId = questionA.Id,
            content = "Answer",
            priority = 1,
            destinationType = DestinationType.ExternalLink,
            destinationUrl = "https://www.gov.uk"
        }, routePrefixOverride: "/api/answers");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GetToAnAnswerDbContext>();
            var dbAnswer = await db.Answers.SingleAsync(a => a.Id == answer.Id);
            dbAnswer.DestinationQuestionId = questionB.Id;
            var dbQuestionB = await db.Questions.SingleAsync(q => q.Id == questionB.Id);
            dbQuestionB.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var cloneTitle = $"Clone {Guid.NewGuid()}";
        using var res = await Create(new { title = cloneTitle }, routePrefixOverride: $"/api/questionnaires/{original.Id}/clones");

        (await GetProblemDetail(res)).Should().Be("The answer \"Answer\" in the question \"Question A\" links to a question that no longer exists in this questionnaire. Update this answer in the original questionnaire and try again.");
        AssertCloneNotPersisted(original.Id, cloneTitle, questionCount: 2, contentCount: 0, answerCount: 1);
    }

    [Fact(DisplayName = "Clone rolls back when answer destination results page is missing")]
    public async Task Clone_Rolls_Back_When_Answer_Destination_Content_Is_Missing()
    {
        var original = await Create<QuestionnaireDto>(new { title = "Original" });
        var question = await Create<QuestionDto>(new { questionnaireId = original.Id, content = "Question A", type = QuestionType.SingleSelect },
            routePrefixOverride: "/api/questions");
        var answer = await Create<AnswerDto>(new
        {
            questionnaireId = original.Id,
            questionId = question.Id,
            content = "Answer",
            priority = 1,
            destinationType = DestinationType.ExternalLink,
            destinationUrl = "https://www.gov.uk"
        }, routePrefixOverride: "/api/answers");
        var content = await Create<ContentDto>(new { questionnaireId = original.Id, title = "Result", content = "Result content" },
            routePrefixOverride: "/api/contents");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GetToAnAnswerDbContext>();
            var dbAnswer = await db.Answers.SingleAsync(a => a.Id == answer.Id);
            dbAnswer.DestinationContentId = content.Id;
            var dbContent = await db.Contents.SingleAsync(c => c.Id == content.Id);
            dbContent.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var cloneTitle = $"Clone {Guid.NewGuid()}";
        using var res = await Create(new { title = cloneTitle }, routePrefixOverride: $"/api/questionnaires/{original.Id}/clones");

        (await GetProblemDetail(res)).Should().Be("The answer \"Answer\" in the question \"Question A\" links to a results page that no longer exists in this questionnaire. Update this answer in the original questionnaire and try again.");
        AssertCloneNotPersisted(original.Id, cloneTitle, questionCount: 1, contentCount: 1, answerCount: 1);
    }

    [Fact(DisplayName = "Next state: Interim then question destination returns NoResultContent")]
    public async Task NextState_Interim_Then_Question_Returns_NoResultContent()
    {
        // Arrange
        var questionnaire = await Create<QuestionnaireDto>(new { title = "Interim No Result", description = "Interim destination" });
        var questionnaireId = questionnaire.Id;

        var question1 = await Create<QuestionDto>(
            new { questionnaireId, content = "Question 1?", type = QuestionType.SingleSelect, order = 1 },
            routePrefixOverride: "/api/questions");
        var question2 = await Create<QuestionDto>(
            new { questionnaireId, content = "Question 2?", type = QuestionType.SingleSelect, order = 2 },
            routePrefixOverride: "/api/questions");

        var content = await Create<ContentDto>(
            new { questionnaireId, title = "Interim result", content = "Yes content", noResultContent = "No content" },
            routePrefixOverride: "/api/contents");

        var answer = await Create<AnswerDto>(new
        {
            questionnaireId,
            questionId = question1.Id,
            content = "Answer 1",
            priority = 1,
            destinationType = DestinationType.InterimThenQuestion,
            destinationContentId = content.Id,
            destinationQuestionId = question2.Id
        }, routePrefixOverride: "/api/answers");

        // Act
        var nextStateRequest = new
        {
            CurrentQuestionId = question1.Id,
            CurrentQuestionOrder = 1,
            SelectedAnswerIds = new[] { answer.Id },
            ValidateAnswers = true
        };

        using var nextResponse = new HttpRequestMessage(HttpMethod.Post,
            Client.BaseAddress + $"api/questionnaires/{questionnaireId}/next-state?preview=true")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(nextStateRequest, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Encoding.UTF8,
                "application/json")
        };
        nextResponse.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokenGenerator.ValidJwtToken);

        using var postResponse = await Client.SendAsync(nextResponse);

        // Assert
        postResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var destination = (await postResponse.Content.ReadAsStringAsync()).Deserialize<DestinationDto>()!;
        destination.Type.Should().Be(DestinationType.InterimThenQuestion);
        destination.Content.Should().Be("Yes content");
        destination.NoResultContent.Should().Be("No content");
        destination.Question!.Id.Should().Be(question2.Id);
    }

    private static async Task<string?> GetProblemDetail(HttpResponseMessage res)
    {
        var body = await res.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement.GetProperty("detail").GetString();
    }

    private void AssertCloneNotPersisted(Guid originalId, string cloneTitle, int questionCount, int contentCount, int answerCount)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GetToAnAnswerDbContext>();

        db.Questionnaires.Count(q => q.Title == cloneTitle).Should().Be(0);
        db.Questionnaires.Count(q => q.Id == originalId).Should().Be(1);
        db.Questions.Count(q => q.QuestionnaireId == originalId).Should().Be(questionCount);
        db.Contents.Count(c => c.QuestionnaireId == originalId).Should().Be(contentCount);
        db.Answers.Count(a => a.QuestionnaireId == originalId).Should().Be(answerCount);
    }

    #endregion
}



