using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodexModelSwitcher
{
    internal enum CheckStatus { Passed, Failed, Unsupported, NotTested }

    internal sealed class DiagnosticReport
    {
        internal static readonly string[] Checks = {
            "Endpoint connectivity", "API authentication", "Model discovery",
            "Responses API", "Streaming", "Function calling", "Vision"
        };
        internal readonly Dictionary<string, Tuple<CheckStatus, string>> Results =
            Checks.ToDictionary(name => name, name => Tuple.Create(CheckStatus.NotTested, "Not run."));
        internal readonly List<string> ModelIds = new List<string>();
        internal void Set(string check, CheckStatus status, string summary) { Results[check] = Tuple.Create(status, summary); }
    }

    // A future gateway can supply a Responses endpoint without changing config persistence or diagnostics UI.
    internal interface IConnectionProbe
    {
        Task<DiagnosticReport> Run(Provider provider, Model model, bool vision, CancellationToken cancel);
    }

    internal sealed class DirectConnectionProbe : IConnectionProbe
    {
        private const int MaxBytes = 1024 * 1024;
        private readonly HttpMessageHandler testHandler;
        internal DirectConnectionProbe(HttpMessageHandler handler = null) { testHandler = handler; }

        public async Task<DiagnosticReport> Run(Provider provider, Model model, bool vision, CancellationToken cancel)
        {
            Registry.Validate(provider, true);
            Uri endpoint = Registry.Endpoint(provider.BaseUrl);
            var report = new DiagnosticReport();
            string key = provider.Auth == Registry.Bearer ? CredentialStore.Load(provider.CredentialRef, provider.BaseUrl) : null;
            bool missingKey = provider.Auth == Registry.Bearer && string.IsNullOrWhiteSpace(key);
            if (missingKey) report.Set("API authentication", CheckStatus.Failed, "Save an encrypted key for this endpoint first.");
            if (provider.Auth == Registry.None) report.Set("API authentication", CheckStatus.Unsupported, "No authentication configured.");
            using (var handler = testHandler == null ? new HttpClientHandler
                { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false, UseProxy = !endpoint.IsLoopback } : testHandler)
            using (var client = new HttpClient(handler, false))
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
                Reply models = await Send(client, endpoint, "models", provider.Headers, key, null, false, cancel).ConfigureAwait(false);
                report.Set("Endpoint connectivity", models.Status > 0 ? CheckStatus.Passed : CheckStatus.Failed,
                    models.Status > 0 ? "Endpoint answered with HTTP " + models.Status + "." : models.Summary);
                if (!missingKey && (models.Status == 401 || models.Status == 403) && provider.Auth == Registry.Bearer)
                    report.Set("API authentication", CheckStatus.Failed, models.Summary);
                var found = FindModels(models.Json);
                if (models.Ok && found != null)
                {
                    report.ModelIds.AddRange(found.Take(1000));
                    report.Set("Model discovery", CheckStatus.Passed,
                        found.Count + " model IDs returned." + (model != null && !found.Contains(model.Id) ? " Selected model was not listed." : ""));
                }
                else report.Set("Model discovery", models.Status == 404 || models.Status == 405
                    ? CheckStatus.Unsupported : CheckStatus.Failed, models.Ok ? "The endpoint did not return a model list." : models.Summary);

                if (provider.Protocol != Registry.Responses)
                {
                    foreach (string check in DiagnosticReport.Checks.Skip(3))
                        report.Set(check, CheckStatus.Unsupported, "This template is configured for Chat Completions; Direct Mode requires Responses.");
                    return report;
                }
                if (missingKey || model == null || cancel.IsCancellationRequested) return report;

                var baseline = Body(model, "Reply OK.", false);
                Reply response = await Send(client, endpoint, "responses", provider.Headers, key, baseline, false, cancel).ConfigureAwait(false);
                if (response.Status > 0 && models.Status == 0)
                    report.Set("Endpoint connectivity", CheckStatus.Passed, "Responses endpoint answered with HTTP " + response.Status + ".");
                bool validResponse = response.Ok && IsResponse(response.Json);
                report.Set("Responses API", validResponse ? CheckStatus.Passed : response.RouteMissing ? CheckStatus.Unsupported : CheckStatus.Failed,
                    validResponse ? "Received a Responses object." : response.Ok ? "The endpoint did not return a Responses object." : response.Summary);
                if (provider.Auth == Registry.Bearer && (validResponse || response.Status == 401 || response.Status == 403))
                    report.Set("API authentication", validResponse ? CheckStatus.Passed : CheckStatus.Failed,
                        validResponse ? "An authenticated Responses request was accepted." : response.Summary);
                if (!validResponse || cancel.IsCancellationRequested) return report;

                Reply stream = await Send(client, endpoint, "responses", provider.Headers, key, Body(model, "Reply OK.", true), true, cancel).ConfigureAwait(false);
                report.Set("Streaming", stream.Ok && stream.Completed ? CheckStatus.Passed : CheckStatus.Failed,
                    stream.Ok && stream.Completed ? "Received a valid Responses SSE completion event." : stream.Summary);

                if (model.Tools == "No") report.Set("Function calling", CheckStatus.Unsupported, "Disabled in the model profile.");
                else if (!cancel.IsCancellationRequested)
                {
                    var body = Body(model, "Call cms_probe with value ok.", false);
                    body["tools"] = new[] { new { type = "function", name = "cms_probe", description = "A harmless diagnostic; never executed.",
                        parameters = new { type = "object", properties = new { value = new { type = "string" } },
                            required = new[] { "value" }, additionalProperties = false }, strict = true } };
                    body["tool_choice"] = new { type = "function", name = "cms_probe" };
                    Reply tools = await Send(client, endpoint, "responses", provider.Headers, key, body, false, cancel).ConfigureAwait(false);
                    bool called = tools.Ok && Items(tools.Json, "output").Any(item => Get(item, "type") as string == "function_call" &&
                        Get(item, "name") as string == "cms_probe" && ValidArguments(Get(item, "arguments") as string));
                    report.Set("Function calling", called ? CheckStatus.Passed : tools.Status == 400 || tools.Status == 422
                        ? CheckStatus.Unsupported : CheckStatus.Failed,
                        called ? "Received the expected function name and arguments. Nothing was executed."
                            : tools.Ok ? "The expected function call was absent." : tools.Summary);
                }

                if (model.Vision == "No") report.Set("Vision", CheckStatus.Unsupported, "Disabled in the model profile.");
                else if (vision && !cancel.IsCancellationRequested)
                {
                    var input = new[] { new { role = "user", content = new object[] {
                        new { type = "input_text", text = "Is the square red or blue? Reply RED or BLUE only." },
                        new { type = "input_image", image_url = TestImage(), detail = "low" }
                    } } };
                    Reply image = await Send(client, endpoint, "responses", provider.Headers, key, Body(model, input, false), false, cancel).ConfigureAwait(false);
                    bool recognized = image.Ok && Items(image.Json, "output").SelectMany(item => Items(item, "content"))
                        .Any(part => string.Equals((Get(part, "text") as string ?? "").Trim().TrimEnd('.'), "red", StringComparison.OrdinalIgnoreCase));
                    report.Set("Vision", recognized ? CheckStatus.Passed : image.Status == 400 || image.Status == 422
                        ? CheckStatus.Unsupported : CheckStatus.Failed,
                        recognized ? "The model identified the synthetic red square." : image.Ok ? "The expected color was absent." : image.Summary);
                }
            }
            return report;
        }

        private static Dictionary<string, object> Body(Model model, object input, bool stream)
        {
            var body = new Dictionary<string, object> { { "model", model.Id }, { "input", input }, { "stream", stream }, { "max_output_tokens", 128 } };
            string effort = model.OverridesReasoning ?? model.Reasoning;
            if (!string.IsNullOrEmpty(effort))
                body["reasoning"] = new { effort = effort };
            return body;
        }

        private static async Task<Reply> Send(HttpClient client, Uri endpoint, string route, Dictionary<string, string> headers,
            string key, Dictionary<string, object> body, bool stream, CancellationToken cancel)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using (var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, new Uri(endpoint, route)))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(stream ? "text/event-stream" : "application/json"));
                if (!string.IsNullOrEmpty(key)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                foreach (var header in headers) request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                if (body != null) request.Content = new StringContent(LocalJson.Write(body), Encoding.UTF8, "application/json");
                try
                {
                    using (HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    using (var cancelBody = timeout.Token.Register(response.Dispose))
                    {
                        var reply = new Reply { Status = (int)response.StatusCode };
                        if (reply.Status >= 300 && reply.Status <= 399)
                        {
                            reply.Summary = "HTTP redirect blocked. Enter the destination as the base URL explicitly.";
                            return reply;
                        }
                        if (stream && reply.Ok && (response.Content.Headers.ContentType == null ||
                            response.Content.Headers.ContentType.MediaType != "text/event-stream"))
                        {
                            reply.Summary = "The server did not send an SSE response.";
                            return reply;
                        }
                        using (Stream content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            if (stream && reply.Ok)
                            {
                                reply.Completed = await ReadSse(content, timeout.Token).ConfigureAwait(false);
                                reply.Summary = "The SSE stream ended without response.completed, or the probe reached its token limit.";
                                return reply;
                            }
                            reply.Json = Parse(await ReadLimited(content, timeout.Token).ConfigureAwait(false));
                        }
                        reply.Summary = Describe(reply.Status, Get(Get(reply.Json, "error"), "code") as string);
                        return reply;
                    }
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (HttpRequestException) { }
                catch (IOException) { }
                catch (InvalidDataException) { return new Reply { Summary = "The diagnostic response exceeded its size limit." }; }
                return new Reply { Summary = cancel.IsCancellationRequested ? "Cancelled." : timeout.IsCancellationRequested
                    ? "Request timed out after 20 seconds." : "Network, DNS or TLS error. Check the endpoint and connection." };
            }
        }

        private static async Task<string> ReadLimited(Stream stream, CancellationToken cancel)
        {
            using (var output = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int count;
                while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, cancel).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + count > MaxBytes) throw new InvalidDataException();
                    output.Write(buffer, 0, count);
                }
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }

        private static async Task<bool> ReadSse(Stream stream, CancellationToken cancel)
        {
            byte[] buffer = new byte[4096];
            int count, total = 0;
            var line = new List<byte>();
            var eventData = new StringBuilder();
            while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, cancel).ConfigureAwait(false)) > 0)
            {
                if ((total += count) > MaxBytes) throw new InvalidDataException();
                for (int i = 0; i < count; i++)
                {
                    if (buffer[i] != 10) { line.Add(buffer[i]); continue; }
                    string current = Encoding.UTF8.GetString(line.ToArray()).TrimEnd('\r');
                    line.Clear();
                    if (current.StartsWith("data:", StringComparison.Ordinal)) eventData.AppendLine(current.Substring(5).TrimStart());
                    else if (current.Length == 0 && eventData.Length > 0)
                    {
                        object packet = Parse(eventData.ToString());
                        if ((Get(packet, "type") as string) == "response.completed" && IsResponse(Get(packet, "response"))) return true;
                        eventData.Clear();
                    }
                }
            }
            return false;
        }

        private static string Describe(int code, string error)
        {
            if (error == "insufficient_quota" || error == "billing_hard_limit_reached" || code == 402)
                return "Insufficient balance or quota. Check provider billing.";
            if (error == "model_not_found") return "The selected model is unavailable or the key lacks model access.";
            if (code == 401 || code == 403) return "Authentication or permission rejected (HTTP " + code + ").";
            if (code == 429) return "Rate limit or quota exceeded (HTTP 429).";
            if (code == 404 || code == 405 || code == 501) return "Route or model not available (HTTP " + code + "). Check the base URL, model and protocol.";
            if (code == 400 || code == 422) return "The provider rejected the request shape or the selected model (HTTP " + code + ").";
            if (code >= 500) return "Provider server error (HTTP " + code + ").";
            return "HTTP " + code + ".";
        }

        private static bool IsResponse(object data)
        {
            return Get(data, "object") as string == "response" && Get(data, "output") is IList;
        }
        private static object Parse(string json)
        {
            try { return LocalJson.Read<object>(json); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        private static object Get(object source, string key)
        {
            var map = source as IDictionary<string, object>;
            object found;
            return map != null && map.TryGetValue(key, out found) ? found : null;
        }
        private static IEnumerable<object> Items(object source, string key)
        {
            var items = Get(source, key) as IList;
            return items == null ? Enumerable.Empty<object>() : items.Cast<object>();
        }
        private static List<string> FindModels(object response)
        {
            return Get(response, "data") is IList ? Items(response, "data").Select(m => Get(m, "id") as string)
                .Where(id => !string.IsNullOrWhiteSpace(id) && id.Length <= 200 && !id.Any(char.IsControl) && !Registry.SecretLike(id))
                .Distinct().ToList() : null;
        }
        private static bool ValidArguments(string json)
        {
            return json != null && Get(Parse(json), "value") as string == "ok";
        }
        private static string TestImage()
        {
            using (var buffer = new MemoryStream())
            using (var image = new Bitmap(64, 64))
            {
                using (Graphics drawing = Graphics.FromImage(image)) drawing.Clear(Color.Red);
                image.Save(buffer, ImageFormat.Png);
                return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
            }
        }

        private sealed class Reply
        {
            internal int Status;
            internal object Json;
            internal bool Completed;
            internal string Summary;
            internal bool Ok { get { return Status >= 200 && Status < 300; } }
            internal bool RouteMissing { get { return (Status == 404 && Get(Get(Json, "error"), "code") as string != "model_not_found") || Status == 405 || Status == 501; } }
        }
    }
}
