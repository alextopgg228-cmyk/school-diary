using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

using Row = System.Collections.Generic.Dictionary<string, object>;

namespace SchoolDiary.Desktop
{
    internal sealed class DiaryClient
    {
        private readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15) };
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private Uri root;
        public string Token { get; set; }

        public void Connect(string address)
        {
            if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != "https" && (uri.Scheme != "http" || !uri.IsLoopback))
                || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new InvalidOperationException("Введите HTTPS-адрес сервера. HTTP поддерживается на localhost.");
            root = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
        }

        public async Task<object> Send(string path, string method = "GET", object payload = null)
        {
            using (var request = new HttpRequestMessage(new HttpMethod(method), new Uri(root, "api/" + path)))
            {
                if (!string.IsNullOrEmpty(Token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
                if (payload != null) request.Content = new StringContent(json.Serialize(payload), Encoding.UTF8, "application/json");
                using (var response = await http.SendAsync(request))
                {
                    var content = await response.Content.ReadAsStringAsync();
                    object data = null;
                    try { data = json.DeserializeObject(content); }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                    if (!response.IsSuccessStatusCode)
                    {
                        var message = (data as Row)?.Text("error");
                        throw new DiaryError(response.StatusCode, string.IsNullOrEmpty(message)
                            ? "Сервер отклонил запрос (" + (int)response.StatusCode + "). Проверьте адрес." : message);
                    }
                    return data ?? throw new InvalidOperationException("Сервер вернул неизвестный формат. Проверьте адрес API.");
                }
            }
        }

        public async Task<Row> Item(string path) => (Row)await Send(path);
        public async Task<List<Row>> Rows(string path) => (await Send(path)).AsRows();
    }

    internal sealed class DiaryError : Exception
    {
        public HttpStatusCode Code { get; }
        public DiaryError(HttpStatusCode code, string message) : base(message) { Code = code; }
    }

    internal static class RowExtensions
    {
        public static object Get(this Row row, string key) =>
            row != null && row.TryGetValue(key, out var value) ? value : null;
        public static string Text(this Row row, string key) => Convert.ToString(row.Get(key));
        public static int Id(this Row row, string key = "id") => Convert.ToInt32(row.Get(key));
        public static List<Row> AsRows(this object items) => items is object[] array ? array.OfType<Row>().ToList() : new List<Row>();
    }
}
