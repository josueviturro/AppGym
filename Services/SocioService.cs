using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Godzilla_Gym
{
    public class SocioService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        };

        private readonly HttpClient _http;

        public SocioService()
        {
            var settings = SupabaseSettings.Instance;

            _http = new HttpClient
            {
                BaseAddress = new Uri($"{settings.Url.TrimEnd('/')}/rest/v1/"),
            };
            _http.DefaultRequestHeaders.Add("apikey", settings.AnonKey);
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.AnonKey);
        }

        // El dni desempata el orden: sin una clave única, al paginar se pueden repetir
        // o saltear filas con el mismo apellido.
        public Task<List<Socio>> GetAllAsync() => GetTodasLasPaginasAsync("socios?select=*&order=apellido,dni");

        public Task<List<Socio>> SearchAsync(string query)
        {
            var q = Uri.EscapeDataString(query ?? string.Empty);
            var filter = $"or=(dni.ilike.*{q}*,nombres.ilike.*{q}*,apellido.ilike.*{q}*)";
            return GetTodasLasPaginasAsync($"socios?{filter}&select=*&order=apellido,dni");
        }

        // Supabase devuelve como máximo 1000 filas por consulta, así que se piden de a
        // páginas hasta que una venga vacía. Sin esto la lista quedaba cortada en 1000.
        private async Task<List<Socio>> GetTodasLasPaginasAsync(string consulta)
        {
            var todas = new List<Socio>();
            while (true)
            {
                var response = await _http.GetAsync($"{consulta}&offset={todas.Count}");
                response.EnsureSuccessStatusCode();
                var pagina = await response.Content.ReadFromJsonAsync<List<Socio>>(JsonOptions) ?? new List<Socio>();
                if (pagina.Count == 0) return todas;
                todas.AddRange(pagina);
            }
        }

        public async Task<Socio> GetByTagAsync(string tag)
        {
            var t = Uri.EscapeDataString(tag ?? string.Empty);
            var response = await _http.GetAsync($"socios?tag=eq.{t}&select=*");
            response.EnsureSuccessStatusCode();
            var results = await response.Content.ReadFromJsonAsync<List<Socio>>(JsonOptions) ?? new List<Socio>();
            return results.Count > 0 ? results[0] : null;
        }

        public async Task<Socio> GetByDniAsync(string dni)
        {
            var d = Uri.EscapeDataString(dni ?? string.Empty);
            var response = await _http.GetAsync($"socios?dni=eq.{d}&select=*");
            response.EnsureSuccessStatusCode();
            var results = await response.Content.ReadFromJsonAsync<List<Socio>>(JsonOptions) ?? new List<Socio>();
            return results.Count > 0 ? results[0] : null;
        }

        public async Task CreateAsync(Socio socio)
        {
            var content = new StringContent(JsonSerializer.Serialize(socio, JsonOptions), Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Post, "socios") { Content = content };
            request.Headers.Add("Prefer", "return=representation");

            var response = await _http.SendAsync(request);

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                throw new InvalidOperationException("Ya existe un socio con ese DNI.");
            }

            response.EnsureSuccessStatusCode();
        }

        public async Task UpdateAsync(string dni, Socio socio)
        {
            var d = Uri.EscapeDataString(dni);
            var content = new StringContent(JsonSerializer.Serialize(socio, JsonOptions), Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Patch, $"socios?dni=eq.{d}") { Content = content };
            request.Headers.Add("Prefer", "return=representation");

            var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
        }

        public async Task UpdateVencimientoAsync(string dni, DateTime nuevaFechaVencimiento, string arancel)
        {
            var d = Uri.EscapeDataString(dni);
            var payload = new Dictionary<string, string>
            {
                ["fecha_vencimiento"] = nuevaFechaVencimiento.ToString("yyyy-MM-dd"),
                ["arancel"] = arancel,
            };
            var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Patch, $"socios?dni=eq.{d}") { Content = content };
            request.Headers.Add("Prefer", "return=representation");

            var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
        }

        public async Task DeleteAsync(string dni)
        {
            var d = Uri.EscapeDataString(dni);
            var response = await _http.DeleteAsync($"socios?dni=eq.{d}");
            response.EnsureSuccessStatusCode();
        }
    }
}
