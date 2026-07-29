using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Godzilla_Gym
{
    public class PlanService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        private readonly HttpClient _http;

        public PlanService()
        {
            var settings = SupabaseSettings.Instance;

            _http = new HttpClient
            {
                BaseAddress = new Uri($"{settings.Url.TrimEnd('/')}/rest/v1/"),
            };
            _http.DefaultRequestHeaders.Add("apikey", settings.AnonKey);
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.AnonKey);
        }

        public async Task<List<Plan>> GetAllAsync()
        {
            var response = await _http.GetAsync("planes?select=*&order=nombre");
            await LanzarSiFallaAsync(response);
            return await response.Content.ReadFromJsonAsync<List<Plan>>(JsonOptions) ?? new List<Plan>();
        }

        public async Task CreateAsync(Plan plan)
        {
            var content = new StringContent(JsonSerializer.Serialize(plan, JsonOptions), Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Post, "planes") { Content = content };
            request.Headers.Add("Prefer", "return=representation");

            var response = await _http.SendAsync(request);
            await LanzarSiFallaAsync(response);
        }

        public async Task DeleteAsync(long id)
        {
            var response = await _http.DeleteAsync($"planes?id=eq.{id}");
            await LanzarSiFallaAsync(response);
        }

        private static async Task LanzarSiFallaAsync(HttpResponseMessage response)
        {
            if (response.IsSuccessStatusCode) return;

            var detalle = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"Supabase respondió {(int)response.StatusCode} ({response.StatusCode}): {detalle}");
        }
    }
}
