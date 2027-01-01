using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AutoPilot.Helper
{
    /// <summary>Carries out what the server asks, one order at a time.</summary>
    public sealed class Worker
    {
        readonly Func<IReadOnlyList<ChosenProgram>> chosen;
        ProgramWindow? window;
        bool stopped;
        long lastId;
        Dictionary<string, object?>? lastAnswer;

        /// <summary>The name of the program in use, or null when the work is over.</summary>
        public event Action<string?>? Working;

        /// <summary>A technical note about something that did not work. It holds no text from the program.</summary>
        public event Action<string>? Failed;

        public Worker(Func<IReadOnlyList<ChosenProgram>> chosen) => this.chosen = chosen;

        /// <summary>The person's stop button. Nothing more happens until a new task begins.</summary>
        public void Stop()
        {
            stopped = true;
            window = null;
            Working?.Invoke(null);
        }

        public Dictionary<string, object?> Answer(long id, IDictionary<string, object?> order)
        {
            // An answer that got lost is sent again. Nothing is ever done twice.
            if (id == lastId && lastAnswer != null) return lastAnswer;
            var answer = new Dictionary<string, object?> { ["id"] = id };
            Task<object?> work = Task.Run(() => Do(order));
            try
            {
                if (work.Wait(TimeSpan.FromSeconds(35))) answer["value"] = work.Result;
                else
                {
                    answer["error"] = "TOO_SLOW";
                    Failed?.Invoke($"{order["do"]}: too slow");
                }
            }
            catch (AggregateException cause)
            {
                answer["error"] = (cause.InnerException as Problem)?.Code ?? "NOT_DONE";
                Failed?.Invoke($"{order["do"]}: {answer["error"]} {(cause.InnerException is Problem ? "" : cause.InnerException?.ToString())}");
            }
            if (stopped && order["do"] as string != "close") { answer.Remove("value"); answer["error"] = "STOPPED"; }
            lastId = id;
            return lastAnswer = answer;
        }

        object? Do(IDictionary<string, object?> order)
        {
            string what = order["do"] as string ?? "";
            if (what == "open")
            {
                stopped = false;
                // Only what the person chose here counts, whatever the server believes.
                ChosenProgram program = chosen().FirstOrDefault(entry => entry.Key == order["program"] as string) ?? throw new Problem("PROGRAM_NOT_CHOSEN");
                if (!Rules.MayChoose(program.Path)) throw new Problem("PROGRAM_NOT_CHOSEN");
                Working?.Invoke(program.Name);
                window = ProgramWindow.Open(program, order["may_fill"] is true);
                return null;
            }
            if (what == "close")
            {
                window = null;
                Working?.Invoke(null);
                return null;
            }
            ProgramWindow now = stopped ? throw new Problem("STOPPED") : window ?? throw new Problem("PROGRAM_CLOSED");
            return what switch
            {
                "view" => now.View(),
                "press" => now.Press(order),
                "fill" => now.Fill(order),
                "enter" => now.Enter(order),
                "scroll" => now.Scroll(order["down"] is true),
                "at" => now.At(Convert.ToInt32(order["x"]), Convert.ToInt32(order["y"])),
                "figure" => now.Figure((IDictionary<string, object?>)order["place"]!),
                "picture" => now.Picture(),
                _ => throw new InvalidOperationException("Unknown order"),
            };
        }
    }
}
