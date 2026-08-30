using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Godzilla_Gym
{
    public class MercadoPagoService
    {
        private readonly HttpClient _http;

        public MercadoPagoService()
        {
            var settings = MercadoPagoSettings.Instance;

            _http = new HttpClient
            {
                BaseAddress = new Uri("https://api.mercadopago.com/"),
            };
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.AccessToken);
        }

        // Crea la preferencia de pago (Checkout Pro) y devuelve el link que se convierte en QR.
        public async Task<string> CrearPreferenciaAsync(string descripcion, decimal monto, string referenciaExterna)
        {
            var body = new
            {
                items = new[]
                {
                    new
                    {
                        title = descripcion,
                        quantity = 1,
                        unit_price = monto,
                        currency_id = "ARS",
                    },
                },
                external_reference = referenciaExterna,
                // Deja como única forma de pago el dinero en cuenta/transferencia (no se
                // puede excluir, siempre queda disponible) y saca tarjetas y pago en
                // efectivo por ticket, que tienen comisión mucho más alta.
                payment_methods = new
                {
                    excluded_payment_types = new object[]
                    {
                        new { id = "credit_card" },
                        new { id = "debit_card" },
                        new { id = "prepaid_card" },
                        new { id = "ticket" },
                    },
                },
            };

            var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            var response = await _http.PostAsync("checkout/preferences", content);
            var json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Mercado Pago respondió {(int)response.StatusCode} ({response.StatusCode}): {json}");
            }

            using var doc = JsonDocument.Parse(json);
            var raiz = doc.RootElement;

            // Mercado Pago devuelve "sandbox_init_point" siempre, tanto con credenciales
            // de prueba como de producción — no sirve para distinguir el modo. Usamos
            // siempre "init_point": es el correcto para producción, y funciona igual
            // para credenciales de prueba.
            return raiz.GetProperty("init_point").GetString()!;
        }

        // Devuelve el estado del pago más reciente para esa referencia ("approved", "pending", etc.),
        // o null si todavía no hay ningún pago asociado.
        public async Task<string?> BuscarEstadoPagoAsync(string referenciaExterna)
        {
            var response = await _http.GetAsync($"v1/payments/search?external_reference={Uri.EscapeDataString(referenciaExterna)}");
            var json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Mercado Pago respondió {(int)response.StatusCode} ({response.StatusCode}): {json}");
            }

            using var doc = JsonDocument.Parse(json);
            var resultados = doc.RootElement.GetProperty("results");
            if (resultados.GetArrayLength() == 0) return null;

            return resultados[0].GetProperty("status").GetString();
        }
    }
}
