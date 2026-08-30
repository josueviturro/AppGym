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
    public class ProductoService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        private readonly HttpClient _http;

        public ProductoService()
        {
            var settings = SupabaseSettings.Instance;

            _http = new HttpClient
            {
                BaseAddress = new Uri($"{settings.Url.TrimEnd('/')}/rest/v1/"),
            };
            _http.DefaultRequestHeaders.Add("apikey", settings.AnonKey);
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.AnonKey);
        }

        public async Task<List<Producto>> GetAllAsync()
        {
            var response = await _http.GetAsync("productos?select=*&order=nombre");
            await LanzarSiFallaAsync(response);
            return await response.Content.ReadFromJsonAsync<List<Producto>>(JsonOptions) ?? new List<Producto>();
        }

        public async Task CreateAsync(Producto producto)
        {
            var content = new StringContent(JsonSerializer.Serialize(producto, JsonOptions), Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Post, "productos") { Content = content };
            request.Headers.Add("Prefer", "return=representation");

            var response = await _http.SendAsync(request);
            await LanzarSiFallaAsync(response);
        }

        public async Task UpdateAsync(Producto producto)
        {
            // "id" es una columna GENERATED ALWAYS AS IDENTITY: Postgres no permite
            // reescribirla ni con el mismo valor, así que solo va en el filtro de la URL,
            // nunca en el cuerpo del PATCH.
            var cambios = new { nombre = producto.Nombre, precio = producto.Precio };
            var content = new StringContent(JsonSerializer.Serialize(cambios), Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Patch, $"productos?id=eq.{producto.Id}") { Content = content };
            request.Headers.Add("Prefer", "return=representation");

            var response = await _http.SendAsync(request);
            await LanzarSiFallaAsync(response);
        }

        public async Task DeleteAsync(long id)
        {
            var response = await _http.DeleteAsync($"productos?id=eq.{id}");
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
