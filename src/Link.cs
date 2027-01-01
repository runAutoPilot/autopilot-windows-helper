using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AutoPilot.Helper
{
    public enum State { Connected, NoConnection, Removed, NotAllowed }

    /// <summary>Talks to AutoPilot. This computer always makes the call, so nothing can call it from outside.</summary>
    public sealed class Link
    {
        static readonly JavaScriptSerializer Json = new() { MaxJsonLength = int.MaxValue, RecursionLimit = 50 };
        readonly HttpClient http;
        public string? Token { get; set; }

        public Link(string server)
        {
            var address = new Uri(server.TrimEnd('/') + "/");
            if (address.Scheme != "https" && !address.IsLoopback) throw new ArgumentException("Only a secure address is used");
            http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(60) };
        }

        sealed class Refused : Exception
        {
            public HttpStatusCode Status { get; }
            public Refused(HttpStatusCode status, string message) : base(message) => Status = status;
        }

        async Task<object?> Call(string path, object body, CancellationToken stop)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/computer-helper/" + path)
            {
                Content = new StringContent(Json.Serialize(body), Encoding.UTF8, "application/json"),
            };
            if (Token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            using HttpResponseMessage response = await http.SendAsync(request, stop).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var answer = Parse(text);
            if (response.IsSuccessStatusCode) return answer != null && answer.TryGetValue("data", out object? data) ? data : null;
            throw new Refused(response.StatusCode, Message(answer) ?? "AutoPilot did not answer. Try again in a minute.");
        }

        static IDictionary<string, object?>? Parse(string text)
        {
            try { return Json.DeserializeObject(text) as IDictionary<string, object?>; }
            catch (ArgumentException) { return null; }
        }

        static string? Message(IDictionary<string, object?>? answer) =>
            answer != null && answer.TryGetValue("error", out object? error) && error is IDictionary<string, object?> details
                && details.TryGetValue("message", out object? message) ? message as string : null;

        /// <summary>Returns the company, or throws with a message for the person.</summary>
        public async Task<string> Connect(string code)
        {
            Token = null;
            try
            {
                var answer = (IDictionary<string, object?>)(await Call("connect", new { code, name = Environment.MachineName }, CancellationToken.None).ConfigureAwait(false))!;
                Token = (string)answer["token"]!;
                return answer["company"] as string ?? "";
            }
            catch (Exception cause) when (cause is HttpRequestException or TaskCanceledException)
            {
                throw new InvalidOperationException("No connection to AutoPilot. Check the internet and try again.");
            }
            catch (Refused cause)
            {
                throw new InvalidOperationException(cause.Status == HttpStatusCode.BadRequest && !cause.Message.Contains("code") ? "Type the whole code from AutoPilot." : cause.Message);
            }
        }

        public Task Leave() => Call("leave", new { }, new CancellationTokenSource(5000).Token);

        /// <summary>Asks for work until it is told to stop. "programs" gives the list when it has changed.</summary>
        public async Task Serve(Worker worker, Func<object?> programs, Action<State> tell, CancellationToken stop)
        {
            object? answer = null, list = null;
            while (!stop.IsCancellationRequested)
            {
                int wait = 0;
                try
                {
                    list = programs() ?? list;
                    if (list != null)
                    {
                        await Call("programs", new { programs = list }, stop).ConfigureAwait(false);
                        list = null;
                    }
                    object? next = await Call("next", answer == null ? new { } : new { answer }, stop).ConfigureAwait(false);
                    answer = null;
                    tell(State.Connected);
                    if (next is IDictionary<string, object?> work)
                        answer = worker.Answer(Convert.ToInt64(work["id"]), (IDictionary<string, object?>)work["order"]!);
                }
                catch (Refused cause) when (cause.Status == HttpStatusCode.Unauthorized)
                {
                    tell(State.Removed);
                    return;
                }
                catch (Refused cause)
                {
                    tell(cause.Status == HttpStatusCode.BadRequest ? State.NotAllowed : State.NoConnection);
                    // An answer the server does not take must not block the next one.
                    if (cause.Status is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge) answer = null;
                    wait = 10;
                }
                catch (Exception cause) when (cause is HttpRequestException or TaskCanceledException or WebException)
                {
                    if (stop.IsCancellationRequested) return;
                    tell(State.NoConnection);
                    wait = 3;
                }
                if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait), stop).ContinueWith(_ => { }).ConfigureAwait(false);
            }
        }
    }
}
