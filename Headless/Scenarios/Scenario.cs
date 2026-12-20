// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

using NexusUO.Headless.Testing;
using NexusUO.Headless.World;

namespace NexusUO.Headless.Scenarios
{
    /// <summary>
    ///     One step of a scenario. The file format is JSON and every field is
    ///     optional; a step does the fields it has, in this order: act, wait,
    ///     assert.
    /// </summary>
    public sealed class ScenarioStep
    {
        public string Say { get; set; }

        public string Command { get; set; }

        public int[] Walk { get; set; }

        public int Use { get; set; }

        public int Attack { get; set; }

        public int Cast { get; set; }

        public int GumpButton { get; set; }

        public int[] GumpSwitches { get; set; }

        public string Prompt { get; set; }

        /// <summary>A vendor name fragment, or "*" for the nearest vendor menu.</summary>
        public string OpenVendor { get; set; }

        public int VendorRange { get; set; } = 8;

        public bool SellWindow { get; set; }

        /// <summary>A vendor good to buy: a name fragment, a graphic (0xF6B), or "*" for the cheapest good.</summary>
        public string Buy { get; set; }

        /// <summary>How many units Buy asks for. The default is 1.</summary>
        public int BuyAmount { get; set; } = 1;

        /// <summary>An item the vendor wants: a name fragment, a graphic (0xF6B), or "*" for the first wanted line.</summary>
        public string Sell { get; set; }

        /// <summary>How many units Sell offers. The default is 1.</summary>
        public int SellAmount { get; set; } = 1;

        /// <summary>
        ///     Several wanted items to sell in one step, each a name fragment, a
        ///     graphic or "*". SellAmount applies to each entry.
        /// </summary>
        public string[] SellItems { get; set; }

        public bool UseHouseSign { get; set; }

        public int HouseRange { get; set; } = 5;

        public int WaitMs { get; set; }

        public string WaitJournal { get; set; }

        public int WaitEffect { get; set; }

        public int WaitForGumpMs { get; set; }

        public string ExpectJournal { get; set; }

        public string ExpectMissingJournal { get; set; }

        public int ExpectEffect { get; set; }

        public int ExpectEffectNearRange { get; set; }

        public string ExpectGumpText { get; set; }

        public int ExpectGumpButton { get; set; }

        public string ExpectMobile { get; set; }

        public int ExpectMobileRange { get; set; } = 20;

        public int ExpectMobileCount { get; set; }

        public int ExpectMobileCountRange { get; set; } = 20;

        public int ExpectVendorStock { get; set; }

        public int ExpectVendorWanted { get; set; }

        public string Note { get; set; }

        public override string ToString()
        {
            if (!string.IsNullOrEmpty(Note))
            {
                return Note;
            }

            if (!string.IsNullOrEmpty(Say))
            {
                return $"say {Say}";
            }

            if (!string.IsNullOrEmpty(Command))
            {
                return $"command {Command}";
            }

            if (!string.IsNullOrEmpty(OpenVendor))
            {
                return $"open vendor {OpenVendor}";
            }

            if (SellWindow)
            {
                return "open the vendor sell window";
            }

            if (!string.IsNullOrEmpty(Buy))
            {
                return BuyAmount == 1
                    ? $"buy {Buy} from the vendor"
                    : $"buy {BuyAmount} of {Buy} from the vendor";
            }

            if (!string.IsNullOrEmpty(Sell))
            {
                return SellAmount == 1
                    ? $"sell {Sell} to the vendor"
                    : $"sell {SellAmount} of {Sell} to the vendor";
            }

            if (SellItems != null && SellItems.Length > 0)
            {
                string items = string.Join(", ", SellItems);

                return SellAmount == 1
                    ? $"sell {items} to the vendor"
                    : $"sell {SellAmount} of each of {items} to the vendor";
            }

            if (UseHouseSign)
            {
                return "use the house sign";
            }

            if (!string.IsNullOrEmpty(ExpectJournal))
            {
                return $"expect message {ExpectJournal}";
            }

            if (ExpectEffect != 0)
            {
                return $"expect effect 0x{ExpectEffect:X}";
            }

            return "step";
        }
    }

    public sealed class ScenarioDefinition
    {
        public string Name { get; set; } = "scenario";

        public string Description { get; set; } = "";

        /// <summary>Slots to walk through; staff scenarios need a GameMaster account.</summary>
        public string Account { get; set; }

        public string Password { get; set; }

        public string Character { get; set; }

        public int[] Walk { get; set; }

        public List<ScenarioStep> Steps { get; set; } = new List<ScenarioStep>();

        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static ScenarioDefinition Load(string path)
        {
            ScenarioDefinition scenario = JsonSerializer.Deserialize<ScenarioDefinition>(File.ReadAllText(path), Json);

            if (scenario == null || scenario.Steps.Count == 0)
            {
                throw new InvalidDataException($"{path} has no steps.");
            }

            scenario.Name ??= Path.GetFileNameWithoutExtension(path);

            return scenario;
        }

        public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }

    public sealed class ScenarioResult
    {
        public string Name { get; set; } = "";

        public bool Passed { get; set; }

        public string Failure { get; set; }

        public List<string> Passed_Steps { get; } = new List<string>();

        public List<string> Trace { get; set; } = new List<string>();

        public double Seconds { get; set; }

        public int Packets { get; set; }

        public string Journal { get; set; } = "";

        public string ToJson() => JsonSerializer.Serialize(this, ScenarioDefinition.Json);

        public override string ToString()
        {
            string head = Passed ? $"PASS {Name}" : $"FAIL {Name}";

            return Failure == null
                ? $"{head} in {Seconds:0.0} s, {Packets} packets"
                : $"{head} in {Seconds:0.0} s: {Failure}";
        }
    }

    /// <summary>
    ///     Runs the steps in order. A failing assertion stops the run, because every
    ///     later step would act on a world that is already wrong.
    /// </summary>
    public static class ScenarioRunner
    {
        public static ScenarioResult Run(Session session, ScenarioDefinition scenario, SessionOptions options)
        {
            var result = new ScenarioResult { Name = scenario.Name };
            var sw = Stopwatch.StartNew();

            try
            {
                if (scenario.Walk != null && scenario.Walk.Length > 0)
                {
                    WalkAndCheck(session, scenario.Walk, result);
                }

                foreach (ScenarioStep step in scenario.Steps)
                {
                    Execute(session, step);
                    result.Passed_Steps.Add(step.ToString());
                }

                result.Passed = true;
            }
            catch (AssertionFailure failure)
            {
                result.Failure = failure.Message;
            }
            catch (Exception ex)
            {
                result.Failure = $"{ex.GetType().Name}: {ex.Message}";
            }
            finally
            {
                result.Seconds = sw.Elapsed.TotalSeconds;
                result.Packets = session.World.Packets.Count;
                result.Trace = session.TraceLog;
                result.Journal = session.World.JournalText(8);
            }

            return result;
        }

        /// <summary>
        ///     Walks, and fails when the shard rejects the first step. A walk that
        ///     moved nothing used to pass, which hid a wrong sequence number.
        /// </summary>
        private static void WalkAndCheck(Session session, int[] directions, ScenarioResult result)
        {
            int walked = session.Walk(directions);
            string stopped = session.LastWalkStoppedStep > 0
                ? $" (step {session.LastWalkStoppedStep} {session.LastWalkStopReason})"
                : "";

            result.Passed_Steps.Add($"walked {walked} of {directions.Length} steps{stopped}");

            if (walked == 0)
            {
                throw new AssertionFailure(FirstStepFailure(session, directions.Length));
            }
        }

        private static string FirstStepFailure(Session session, int count)
        {
            return session.LastWalkStopReason == "no ack"
                ? $"the shard sent no acknowledgement for the first of {count} steps"
                : $"the shard rejected the first of {count} steps";
        }

        private static void Execute(Session session, ScenarioStep step)
        {
            if (!string.IsNullOrEmpty(step.Say))
            {
                session.Say(step.Say);
            }

            if (!string.IsNullOrEmpty(step.Command))
            {
                session.Command(step.Command);
            }

            if (step.Walk != null && step.Walk.Length > 0)
            {
                // A step the shard rejects must fail the check: a walk that does
                // not move used to pass, which hid a wrong sequence number.
                if (session.Walk(step.Walk) == 0)
                {
                    throw new AssertionFailure(FirstStepFailure(session, step.Walk.Length));
                }
            }

            if (step.Use != 0)
            {
                session.Use(step.Use);
            }

            if (step.Attack != 0)
            {
                session.Attack(step.Attack);
            }

            if (step.Cast != 0)
            {
                session.Cast(step.Cast);
            }

            if (step.GumpButton != 0)
            {
                session.GumpReply(step.GumpButton, step.GumpSwitches);
            }

            if (step.Prompt != null)
            {
                session.PromptReply(step.Prompt);
            }

            if (!string.IsNullOrEmpty(step.OpenVendor))
            {
                if (session.OpenNearbyVendor(step.OpenVendor, step.VendorRange) == 0)
                {
                    throw new AssertionFailure(
                        $"No vendor matching \"{step.OpenVendor}\" within {step.VendorRange} tiles opened a buy window. Journal was:\n{session.World.JournalText(4)}");
                }
            }

            if (!string.IsNullOrEmpty(step.Buy))
            {
                if (!session.BuyFromVendor(step.Buy, step.BuyAmount, out string buyError))
                {
                    throw new AssertionFailure(buyError);
                }
            }

            if (step.SellWindow)
            {
                if (!session.OpenSellWindow())
                {
                    throw new AssertionFailure(
                        $"The open vendor did not answer with a sell window. Journal was:\n{session.World.JournalText(4)}");
                }
            }

            if (!string.IsNullOrEmpty(step.Sell))
            {
                if (!session.SellToVendor(step.Sell, step.SellAmount, out string sellError))
                {
                    throw new AssertionFailure(sellError);
                }
            }

            if (step.SellItems != null)
            {
                foreach (string selector in step.SellItems)
                {
                    if (string.IsNullOrEmpty(selector))
                    {
                        continue;
                    }

                    if (!session.SellToVendor(selector, step.SellAmount, out string sellListError))
                    {
                        throw new AssertionFailure(sellListError);
                    }
                }
            }

            if (step.UseHouseSign)
            {
                if (!session.UseHouseSign(step.HouseRange))
                {
                    throw new AssertionFailure(
                        $"No house sign within {step.HouseRange} tiles opened a house window. Journal was:\n{session.World.JournalText(4)}");
                }
            }

            if (!string.IsNullOrEmpty(step.WaitJournal))
            {
                Expect.JournalContains(session, step.WaitJournal);
            }

            if (step.WaitEffect != 0)
            {
                Expect.Effect(session, step.WaitEffect);
            }

            if (step.WaitForGumpMs > 0)
            {
                Expect.Gump(session, TimeSpan.FromMilliseconds(step.WaitForGumpMs));
            }

            if (step.WaitMs > 0)
            {
                session.WaitUntil(_ => false, TimeSpan.FromMilliseconds(step.WaitMs));
            }

            if (!string.IsNullOrEmpty(step.ExpectJournal))
            {
                Expect.JournalContains(session, step.ExpectJournal);
            }

            if (!string.IsNullOrEmpty(step.ExpectMissingJournal))
            {
                Expect.JournalMissing(session, step.ExpectMissingJournal);
            }

            if (step.ExpectEffect != 0)
            {
                int range = step.ExpectEffectNearRange > 0 ? step.ExpectEffectNearRange : 3;

                Expect.EffectNear(session, step.ExpectEffect, session.World.X, session.World.Y, range);
            }

            if (!string.IsNullOrEmpty(step.ExpectGumpText))
            {
                Expect.GumpText(session, step.ExpectGumpText);
            }

            if (step.ExpectGumpButton != 0)
            {
                Expect.GumpButton(session, step.ExpectGumpButton);
            }

            if (!string.IsNullOrEmpty(step.ExpectMobile))
            {
                Expect.MobileNear(session, step.ExpectMobile, step.ExpectMobileRange);
            }

            if (step.ExpectMobileCount > 0)
            {
                Expect.MobileCount(session, step.ExpectMobileCount, step.ExpectMobileCountRange);
            }

            if (step.ExpectVendorStock > 0)
            {
                Expect.VendorStock(session, step.ExpectVendorStock);
            }

            if (step.ExpectVendorWanted > 0)
            {
                Expect.VendorWanted(session, step.ExpectVendorWanted);
            }
        }
    }
}
