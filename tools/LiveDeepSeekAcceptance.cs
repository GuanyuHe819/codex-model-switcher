using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

namespace CodexModelSwitcher
{
    // Optional local acceptance harness. Uses the existing vault and writes only fixed result labels.
    internal static class LiveDeepSeekAcceptance
    {
        private static readonly Uri Endpoint = new Uri("https://api.deepseek.com/responses");
        private static int requestsStarted;

        private static int Main(string[] args)
        {
            if (args.Length != 1 || args[0] != "--approve-up-to-four-requests") return 2;
            string key;
            try { key = CredentialStore.Load(Registry.DeepSeekReference, Registry.DeepSeekUrl); }
            catch { Console.WriteLine("Blocked: the existing DeepSeek credential could not be opened for this Windows user."); return 3; }
            if (string.IsNullOrWhiteSpace(key))
            {
                Console.WriteLine("Blocked: no existing DeepSeek credential is available in the current local vault.");
                return 3;
            }
            bool success;
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false })
            using (var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
            {
                bool flash = Test(client, key, "deepseek-flash");
                bool pro = Test(client, key, "deepseek-v4-pro");
                success = flash && pro;
            }
            Console.WriteLine("Model requests started: " + requestsStarted);
            return success ? 0 : 1;
        }

        private static bool Test(HttpClient client, string key, string model)
        {
            var input = new
            {
                type = "message",
                role = "user",
                content = new[] { new { type = "input_text", text = "Call cms_probe with value ok. After the tool result, reply OK only." } }
            };
            var tools = new[] { new {
                type = "function", name = "cms_probe", description = "Synthetic acceptance test function.",
                parameters = new { type = "object", properties = new { value = new { type = "string" } },
                    required = new[] { "value" }, additionalProperties = false }, strict = true
            } };
            var body = new Dictionary<string, object> {
                { "model", model }, { "input", new[] { input } }, { "reasoning", new { effort = "none" } },
                { "stream", true }, { "max_output_tokens", 128 }, { "tools", tools },
                { "tool_choice", new { type = "function", name = "cms_probe" } }
            };
            string stage = "Responses, streaming and function call";
            try
            {
                var first = Execute(client, key, body, true);
                object call = Items(first, "output").FirstOrDefault(x => StringField(x, "type") == "function_call" &&
                    StringField(x, "name") == "cms_probe" && StringField(Parse(StringField(x, "arguments")), "value") == "ok");
                string id = StringField(call, "call_id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    Console.WriteLine(model + ": streaming Responses passed; expected function call was absent. Follow-up not attempted.");
                    return false;
                }
                Console.WriteLine(model + ": authenticated Responses, SSE and function call passed.");
                stage = "multi-turn function output";
                body["input"] = new object[] { input, call, new { type = "function_call_output", call_id = id, output = "ok" } };
                body["stream"] = false;
                body["tool_choice"] = "none";
                object second = Execute(client, key, body, false);
                bool verified = Items(second, "output").SelectMany(item => Items(item, "content"))
                    .Any(part => string.Equals((StringField(part, "text") ?? "").Trim().TrimEnd('.'), "OK", StringComparison.OrdinalIgnoreCase));
                Console.WriteLine(model + ": multi-turn function output " + (verified ? "passed." : "did not produce the expected reply."));
                return verified;
            }
            catch (UserError error)
            {
                Console.WriteLine(model + ": " + stage + " failed. " + error.Message);
            }
            catch (OperationCanceledException) { Console.WriteLine(model + ": " + stage + " timed out."); }
            catch { Console.WriteLine(model + ": " + stage + " could not be verified (network, TLS or response format)."); }
            return false;
        }

        private static object Execute(HttpClient client, string key, Dictionary<string, object> body, bool stream)
        {
            if (requestsStarted >= 4) throw new UserError("The four-request ceiling has been reached.");
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
            using (var request = new HttpRequestMessage(HttpMethod.Post, Endpoint))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(stream ? "text/event-stream" : "application/json"));
                request.Content = new StringContent(LocalJson.Write(body), Encoding.UTF8, "application/json");
                requestsStarted++;
                using (var reply = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).GetAwaiter().GetResult())
                using (timeout.Token.Register(reply.Dispose))
                {
                    if (!reply.IsSuccessStatusCode)
                        throw new UserError("HTTP " + (int)reply.StatusCode + ". No response body was printed.");
                    if (stream && (reply.Content.Headers.ContentType == null || reply.Content.Headers.ContentType.MediaType != "text/event-stream"))
                        throw new UserError("Expected text/event-stream.");
                    using (var reader = new StreamReader(reply.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), Encoding.UTF8))
                    {
                        object response = stream ? ReadCompletedEvent(reader) : Parse(ReadBounded(reader));
                        timeout.Token.ThrowIfCancellationRequested();
                        if (StringField(response, "object") != "response" || StringField(response, "status") != "completed")
                            throw new UserError("No completed Responses object was received.");
                        return response;
                    }
                }
            }
        }

        private static string ReadBounded(StreamReader reader)
        {
            char[] buffer = new char[4096];
            var result = new StringBuilder();
            int size;
            while ((size = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (result.Length + size > 1024 * 1024) throw new UserError("The response exceeded the test size limit.");
                result.Append(buffer, 0, size);
            }
            return result.ToString();
        }

        private static object ReadCompletedEvent(StreamReader reader)
        {
            string data = ReadBounded(reader);
            foreach (string message in data.Replace("\r\n", "\n").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string lines = string.Join("\n", message.Split('\n').Where(x => x.StartsWith("data:", StringComparison.Ordinal))
                    .Select(x => x.Substring(5).TrimStart()));
                object packet = Parse(lines);
                if (StringField(packet, "type") == "response.completed") return Field(packet, "response");
            }
            return null;
        }

        private static object Parse(string input) { return string.IsNullOrWhiteSpace(input) ? null : LocalJson.Read<object>(input); }
        private static string StringField(object data, string name) { return Field(data, name) as string; }
        private static object Field(object data, string name)
        {
            var map = data as IDictionary<string, object>;
            object value;
            return map != null && map.TryGetValue(name, out value) ? value : null;
        }
        private static IEnumerable<object> Items(object data, string name)
        {
            var list = Field(data, name) as IList;
            return list == null ? Enumerable.Empty<object>() : list.Cast<object>();
        }
    }
}
