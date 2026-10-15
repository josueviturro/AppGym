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
    public class PagoService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        private readonly HttpClient _http;

        public PagoService()
        {
            var settings = SupabaseSettings.Instance;

            _http = new HttpClient
            {
                BaseAddress = new Uri($"{settings.Url.TrimEnd('/')}/rest/v1/"),
            };
            _http.DefaultRequestHeaders.Add("apikey", settings.AnonKey);
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.AnonKey);
        }

        public async Task RegistrarPagoAsync(Pago pago)
        {
            var content = new StringContent(JsonSerializer.Serialize(pago, JsonOptions), Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Post, "pagos") { Content = content };
            request.Headers.Add("Prefer", "return=representation");

            var response = await _http.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var detalle = await response.Content.ReadAsStringAsync();
                throw new InvalidOperationException($"Supabase respondió {(int)response.StatusCode} ({response.StatusCode}): {detalle}");
            }
        }

        // El id desempata el orden: hay muchos pagos con la misma fecha_pago, y sin una
        // clave única al paginar se pueden repetir o saltear filas.
        public Task<List<Pago>> GetHistorialPorDniAsync(string dni)
        {
            var d = Uri.EscapeDataString(dni);
            return GetTodasLasPaginasAsync($"pagos?socio_dni=eq.{d}&select=*&order=fecha_pago.desc,id.desc");
        }

        public Task<List<Pago>> GetPagosDesdeAsync(DateTime desde)
        {
            var fecha = Uri.EscapeDataString(desde.ToString("yyyy-MM-dd"));
            return GetTodasLasPaginasAsync($"pagos?fecha_pago=gte.{fecha}&select=*&order=fecha_pago.desc,id.desc");
        }

        public Task<List<Pago>> GetPagosPorDiaAsync(DateTime dia)
        {
            var desde = Uri.EscapeDataString(dia.Date.ToString("yyyy-MM-dd"));
            var hasta = Uri.EscapeDataString(dia.Date.AddDays(1).ToString("yyyy-MM-dd"));
            return GetTodasLasPaginasAsync($"pagos?fecha_pago=gte.{desde}&fecha_pago=lt.{hasta}&select=*&order=fecha_pago.desc,id.desc");
        }

        // Supabase devuelve como máximo 1000 filas por consulta, así que se piden de a
        // páginas hasta que una venga vacía. Sin esto el total anual sumaba solo los
        // primeros 1000 pagos.
        private async Task<List<Pago>> GetTodasLasPaginasAsync(string consulta)
        {
            var todos = new List<Pago>();
            while (true)
            {
                var response = await _http.GetAsync($"{consulta}&offset={todos.Count}");
                response.EnsureSuccessStatusCode();
                var pagina = await response.Content.ReadFromJsonAsync<List<Pago>>(JsonOptions) ?? new List<Pago>();
                if (pagina.Count == 0) return todos;
                todos.AddRange(pagina);
            }
        }
    }
}
