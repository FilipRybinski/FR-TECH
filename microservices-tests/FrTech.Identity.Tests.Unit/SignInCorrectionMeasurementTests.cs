using System.Diagnostics;
using System.Text.Json;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Shared.Core.Exceptions;

namespace FrTech.Identity.Tests.Unit;

/// <summary>A fact that runs only when the named environment variable is set (the measurements that need a Release build or other processes).</summary>
public sealed class OptInFactAttribute : FactAttribute
{
    public OptInFactAttribute(string variable)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable)))
        {
            Skip = $"opt-in: set {variable}=1 to run";
        }
    }
}

/// <summary>Adds a fixed delay to every password verification (the positive control of the timing measurement).</summary>
internal sealed class DelayedPasswordManager(IPasswordManager inner, TimeSpan delay) : IPasswordManager
{
    public string Secure(string password) => inner.Secure(password);

    public PasswordVerification Verify(string password, string? securedPassword)
    {
        Thread.Sleep(delay);
        return inner.Verify(password, securedPassword);
    }
}

/// <summary>
/// Measurements of the sign-in correction that need more than one process or a Release build (KON-01 4d plan, C2 and D11). Opt-in:
/// <c>FRTECH_TEST_C2=1</c> starts two worker processes against one PostgreSQL; <c>FRTECH_TEST_TIMING=1</c> runs the timing comparison.
/// The result lines hold counts and times only: no address, code, hash or parameter value.
/// </summary>
public sealed class SignInCorrectionMeasurementTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string WorkerVariable = "FRTECH_C2_WORKER";

    private async Task<Guid> RoleIdAsync()
    {
        await using var db = database.NewContext();
        return (await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User")).Id;
    }

    private async Task SeedAsync(string email, string hash, bool confirmed = true)
    {
        await using var db = database.NewContext();
        var account = new _Identity(email, hash, await RoleIdAsync(), "1", DateTime.UtcNow);
        if (confirmed) account.ConfirmEmail(DateTime.UtcNow);
        db.Identities.Add(account);
        await db.SaveChangesAsync();
    }

    // ---- C2: two real processes ----

    private sealed record WorkerResult(string Label, int Pid, string Kind, int Verified, int Plain, int Locked, int CodeVerified = 0, int CodePlain = 0, int CodeLocked = 0);

    [OptInFact("FRTECH_TEST_C2")]
    public async Task C2_two_processes_use_exactly_the_allowed_checks()
    {
        var folder = Path.GetDirectoryName(typeof(SignInCorrectionMeasurementTests).Assembly.Location)!;
        var configuration = new DirectoryInfo(folder).Parent!.Name;
        var project = Path.GetFullPath(Path.Combine(folder, "..", "..", "..", "FrTech.Identity.Tests.Unit.csproj"));
        var lines = new List<string>();
        foreach (var kind in new[] { "password", "code", "real-current", "real-old", "mixed" })
        {
            var email = $"c2-{Guid.NewGuid():N}@example.com";
            var realHashes = new PasswordManager(PasswordManager.CurrentHasher());
            await SeedAsync(email, kind switch
            {
                "real-current" or "mixed" => realHashes.Secure("synthetic-Pass-1"),
                "real-old" => new PasswordHasher<_Identity>(Microsoft.Extensions.Options.Options.Create(
                    new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2 })).HashPassword(null!, "synthetic-Pass-1"),
                _ => "hashed:password",
            });
            if (kind is "code" or "mixed")
            {
                await using var issuing = new SignInSet(database.ConnectionString, signUpEnabled: false);
                Assert.NotNull(await issuing.MailedCodeAsync(email));
            }

            int before = await ReservationsAsync();
            var start = DateTime.UtcNow.AddSeconds(15).Ticks;
            var output = Path.Combine(Path.GetTempPath(), $"c2-{Guid.NewGuid():N}");
            Directory.CreateDirectory(output);
            var processes = new[] { "A", "B" }.Select(label => Process.Start(new ProcessStartInfo("dotnet",
                $"test \"{project}\" -c {configuration} --no-build -nologo --filter \"FullyQualifiedName~C2_worker\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                Environment =
                {
                    [WorkerVariable] = label, ["FRTECH_C2_CONN"] = database.ConnectionString, ["FRTECH_C2_EMAIL"] = email,
                    ["FRTECH_C2_KIND"] = kind, ["FRTECH_C2_START"] = start.ToString(), ["FRTECH_C2_OUT"] = output,
                },
            })!).ToArray();
            foreach (var process in processes)
            {
                var text = process.StandardOutput.ReadToEndAsync();
                _ = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
                var log = await text;
                Assert.True(process.ExitCode == 0, "worker failed: " + log[^Math.Min(1500, log.Length)..]);
            }

            var results = Directory.GetFiles(output).Select(f => JsonSerializer.Deserialize<WorkerResult>(File.ReadAllText(f))!).ToArray();
            Assert.Equal(2, results.Length);
            Assert.Equal(2, results.Select(r => r.Pid).Distinct().Count());
            var verified = results.Sum(r => r.Verified);
            var granted = await ReservationsAsync() - before;
            if (kind == "mixed")
            {
                lines.Add($"C2 mixed: processes=2 pids={string.Join(",", results.Select(r => $"{r.Label}:{r.Pid}"))} "
                    + $"password-checks={verified} code-checks={results.Sum(r => r.CodeVerified)} reservations={granted} "
                    + $"plain-refusals={results.Sum(r => r.Plain)}+{results.Sum(r => r.CodePlain)} "
                    + $"lockout-answers={results.Sum(r => r.Locked)}+{results.Sum(r => r.CodeLocked)}");
                Assert.Equal(5, verified);
                Assert.Equal(5, results.Sum(r => r.CodeVerified));
                Assert.Equal(10, granted);
                Assert.Equal(4, results.Sum(r => r.Plain));
                Assert.Equal(4, results.Sum(r => r.CodePlain));
                Assert.Equal(21, results.Sum(r => r.Locked));
                Assert.Equal(21, results.Sum(r => r.CodeLocked));
                Assert.All(results, r => Assert.True(r.Plain + r.Locked > 0 && r.CodePlain + r.CodeLocked > 0));
                Directory.Delete(output, recursive: true);
                continue;
            }

            lines.Add($"C2 {kind}: processes=2 pids={string.Join(",", results.Select(r => $"{r.Label}:{r.Pid}"))} "
                + $"verified={string.Join("+", results.Select(r => r.Verified))}={verified} reservations={granted} "
                + $"plain-refusals={results.Sum(r => r.Plain)} lockout-answers={results.Sum(r => r.Locked)}");
            Assert.Equal(5, verified);
            Assert.Equal(5, granted);
            Assert.Equal(4, results.Sum(r => r.Plain));
            Assert.Equal(46, results.Sum(r => r.Locked));
            Directory.Delete(output, recursive: true);
        }

        WriteResult("FRTECH_TEST_C2", lines);
    }

    private async Task<int> ReservationsAsync()
    {
        await using var db = database.NewContext();
        return (await db.SignInAttempts.AsNoTracking().ToListAsync()).Sum(r => r.Reservations.Length);
    }

    [OptInFact(WorkerVariable)]
    public async Task C2_worker()
    {
        var conn = Environment.GetEnvironmentVariable("FRTECH_C2_CONN")!;
        var email = Environment.GetEnvironmentVariable("FRTECH_C2_EMAIL")!;
        var kind = Environment.GetEnvironmentVariable("FRTECH_C2_KIND")!;
        var start = new DateTime(long.Parse(Environment.GetEnvironmentVariable("FRTECH_C2_START")!), DateTimeKind.Utc);
        var verified = 0;
        var wrong = new string('9', EmailSignInCodes.Length);
        var hasher = new CountingHasher(PasswordManager.CurrentHasher());
        var real = new PasswordManager(hasher);
        var tasks = Enumerable.Range(0, 25).Select(n => Task.Run(async () =>
        {
            var recorder = new SqlRecorder();
            IPasswordManager passwords = kind is "real-current" or "real-old" or "mixed"
                ? real
                : new FakePasswordManager { OnVerify = () => Interlocked.Increment(ref verified) };
            await using var set = new SignInSet(conn, false, passwords, null, recorder);
            var asCode = kind == "code" || (kind == "mixed" && n % 2 == (Environment.GetEnvironmentVariable(WorkerVariable) == "A" ? 0 : 1));
            var password = kind is "real-current" or "real-old" or "mixed" ? "wrong-Pass-1" : FakePasswordManager.WrongPassword;
            while (DateTime.UtcNow < start) await Task.Yield();
            try
            {
                if (!asCode) await set.Password.HandleAsync(new SignIn(email, password), default);
                else await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, wrong), default);
                return (Answer: "signed-in", Code: asCode, Counted: recorder.Verifications);
            }
            catch (TooManySignInAttemptsException)
            {
                return (Answer: "locked", Code: asCode, Counted: recorder.Verifications);
            }
            catch (CustomException)
            {
                return (Answer: "plain", Code: asCode, Counted: recorder.Verifications);
            }
        })).ToArray();
        var answers = await Task.WhenAll(tasks);

        var codeAnswers = answers.Where(a => a.Code).ToArray();
        var passwordAnswers = answers.Where(a => !a.Code).ToArray();
        var passwordChecks = kind is "real-current" or "real-old" or "mixed" ? hasher.Verifications : verified;
        var result = new WorkerResult(Environment.GetEnvironmentVariable(WorkerVariable)!, Environment.ProcessId, kind,
            kind == "code" ? codeAnswers.Sum(a => a.Counted) : passwordChecks,
            kind == "code" ? codeAnswers.Count(a => a.Answer == "plain") : passwordAnswers.Count(a => a.Answer == "plain"),
            kind == "code" ? codeAnswers.Count(a => a.Answer == "locked") : passwordAnswers.Count(a => a.Answer == "locked"),
            kind == "mixed" ? codeAnswers.Sum(a => a.Counted) : 0,
            kind == "mixed" ? codeAnswers.Count(a => a.Answer == "plain") : 0,
            kind == "mixed" ? codeAnswers.Count(a => a.Answer == "locked") : 0);
        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("FRTECH_C2_OUT")!, $"{result.Label}.json"),
            JsonSerializer.Serialize(result));
    }

    // ---- D11: the time of a wrong password by account state ----

    private static double Percentile(List<double> sorted, double p) => sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(p * sorted.Count) - 1)];

    private static (double Median, double P95) Summary(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return (Percentile(sorted, 0.5), Percentile(sorted, 0.95));
    }

    private static (double Median, double P95, double MedianLow, double MedianHigh, double P95Low, double P95High) Difference(
        List<double> group, List<double> baseline, Random random)
    {
        var a = Summary(group);
        var b = Summary(baseline);
        var medians = new List<double>();
        var p95s = new List<double>();
        for (var i = 0; i < 1000; i++)
        {
            var x = Summary(Enumerable.Range(0, group.Count).Select(_ => group[random.Next(group.Count)]));
            var y = Summary(Enumerable.Range(0, baseline.Count).Select(_ => baseline[random.Next(baseline.Count)]));
            medians.Add(x.Median - y.Median);
            p95s.Add(x.P95 - y.P95);
        }

        medians.Sort();
        p95s.Sort();
        return (a.Median - b.Median, a.P95 - b.P95, medians[25], medians[974], p95s[25], p95s[974]);
    }

    /// <summary>"Outside" = the whole interval lies beyond a threshold; "inside" = it lies within ±threshold.</summary>
    private static string Verdict((double Median, double P95, double MedianLow, double MedianHigh, double P95Low, double P95High) d)
    {
        const double medianLimit = 5, p95Limit = 15;
        if (d.MedianLow > medianLimit || d.MedianHigh < -medianLimit || d.P95Low > p95Limit || d.P95High < -p95Limit) return "outside";
        if (d.MedianLow >= -medianLimit && d.MedianHigh <= medianLimit && d.P95Low >= -p95Limit && d.P95High <= p95Limit) return "inside";
        return "inconclusive";
    }

    [OptInFact("FRTECH_TEST_TIMING")]
    public async Task D11_a_wrong_password_takes_the_same_time_for_every_account_state()
    {
#if DEBUG
        Assert.Fail("The timing measurement needs a Release build.");
#endif
        var seed = Random.Shared.Next();
        var current = new PasswordManager(PasswordManager.CurrentHasher());
        var oldHasher = new PasswordHasher<_Identity>(Microsoft.Extensions.Options.Options.Create(
            new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2 }));
        var currentHash = current.Secure("synthetic-password");
        var oldHash = oldHasher.HashPassword(null!, "synthetic-password");
        var v3Hash = PasswordManagerCostTests.V3Sha256("synthetic-password");
        var samples = int.TryParse(Environment.GetEnvironmentVariable("FRTECH_TEST_TIMING_SAMPLES"), out var n) && n > 0 ? n : 300;
        var pooled = new Npgsql.NpgsqlConnectionStringBuilder(database.ConnectionString) { Pooling = true }.ConnectionString;
        var lines = new List<string> { $"D11 seed={seed} samples={samples} per group per run; thresholds median ±5 ms, p95 ±15 ms; Release" };
        var failed = false;

        foreach (var load in new[] { false, false, false, true, true, true })
        {
            var random = new Random(seed++);
            using var stop = new CancellationTokenSource();
            var busy = load
                ? Enumerable.Range(0, Math.Max(1, Environment.ProcessorCount / 2)).Select(_ => Task.Run(() =>
                {
                    var x = 1.0;
                    while (!stop.IsCancellationRequested) x = Math.Sqrt(x + 1);
                })).ToArray()
                : [];

            var plan = new List<(string Group, string Email)>();
            foreach (var group in new[] { "absent", "absent2", "current", "old", "v3sha256", "unconfirmedCurrent", "unconfirmedOld", "delayed" })
            {
                for (var i = 0; i < samples; i++)
                {
                    var email = $"d11-{Guid.NewGuid():N}@example.com";
                    if (group == "current") await SeedAsync(email, currentHash);
                    if (group == "old") await SeedAsync(email, oldHash);
                    if (group == "v3sha256") await SeedAsync(email, v3Hash);
                    if (group == "unconfirmedCurrent") await SeedAsync(email, currentHash, confirmed: false);
                    if (group == "unconfirmedOld") await SeedAsync(email, oldHash, confirmed: false);
                    plan.Add((group, email));
                }
            }

            var times = new Dictionary<string, List<double>>();
            foreach (var (group, email) in plan.OrderBy(_ => random.Next()))
            {
                IPasswordManager passwords = group == "delayed" ? new DelayedPasswordManager(current, TimeSpan.FromMilliseconds(20)) : current;
                await using var set = new SignInSet(pooled, signUpEnabled: false, passwords);
                var timer = Stopwatch.StartNew();
                try
                {
                    await set.Password.HandleAsync(new SignIn(email, "wrong-password"), default);
                }
                catch (CustomException)
                {
                }

                timer.Stop();
                if (!times.TryGetValue(group, out var list)) times[group] = list = [];
                list.Add(timer.Elapsed.TotalMilliseconds);
            }

            stop.Cancel();
            await Task.WhenAll(busy);

            var verdicts = new Dictionary<string, string>();
            lines.Add($"run load={(load ? "background" : "idle")}:");
            foreach (var group in new[] { "absent2", "current", "old", "v3sha256", "unconfirmedCurrent", "unconfirmedOld", "delayed" })
            {
                var d = Difference(times[group], times["absent"], random);
                verdicts[group] = Verdict(d);
                lines.Add($"  {group} vs absent: median {d.Median:F1} ms [{d.MedianLow:F1}; {d.MedianHigh:F1}], p95 {d.P95:F1} ms "
                    + $"[{d.P95Low:F1}; {d.P95High:F1}] => {verdicts[group]}");
            }

            failed |= verdicts["absent2"] != "inside" || verdicts["delayed"] != "outside" || verdicts["current"] != "inside"
                      || verdicts["old"] != "inside" || verdicts["v3sha256"] != "inside" || verdicts["unconfirmedCurrent"] != "inside"
                      || verdicts["unconfirmedOld"] != "inside";
        }

        lines.Add(failed ? "D11 result: NOT PASSED (see the groups above)" : "D11 result: PASSED");
        WriteResult("FRTECH_TEST_TIMING", lines);
        Assert.False(failed, string.Join(Environment.NewLine, lines));
    }

    // ---- D11, code: the time of a wrong code by address state ----

    /// <summary>Delays every statement that counts a guess against a code (the positive control of the code timing).</summary>
    private sealed class DelayedCodeStatement(TimeSpan delay) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("\"Attempts\" = ", StringComparison.Ordinal)
                && (command.CommandText.Contains("\"SignInCodes\"", StringComparison.Ordinal)
                    || command.CommandText.Contains("\"SignUpTickets\"", StringComparison.Ordinal)))
            {
                await Task.Delay(delay, cancellationToken);
            }

            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [OptInFact("FRTECH_TEST_TIMING")]
    public async Task D11_a_wrong_code_takes_the_same_time_for_every_address_state()
    {
#if DEBUG
        Assert.Fail("The timing measurement needs a Release build.");
#endif
        var seed = Random.Shared.Next();
        var lines = new List<string> { $"D11-code seed={seed} samples=300 per group per run; thresholds median ±5 ms, p95 ±15 ms; Release; "
            + "real code keys (in-memory key ring)" };
        var failed = false;
        var keys = new SignInCodeKeys(new EphemeralDataProtectionProvider());
        // The test database connection string turns pooling off; thousands of unpooled connections exhaust the local ports.
        var pooled = new Npgsql.NpgsqlConnectionStringBuilder(database.ConnectionString) { Pooling = true }.ConnectionString;
        SignInSet.Keys.Value = keys;
        try
        {
            foreach (var enabled in new[] { false, true })
            {
                string[] groups = enabled
                    ? ["absent", "absent2", "absent-ticket", "unconfirmed-ticket", "confirmed", "confirmed-active-code", "delayed"]
                    : ["absent", "absent2", "confirmed", "confirmed-active-code", "delayed"];
                foreach (var load in new[] { false, false, false, true, true, true })
                {
                    var random = new Random(seed++);
                    using var stop = new CancellationTokenSource();
                    var busy = load
                        ? Enumerable.Range(0, Math.Max(1, Environment.ProcessorCount / 2)).Select(_ => Task.Run(() =>
                        {
                            var x = 1.0;
                            while (!stop.IsCancellationRequested) x = Math.Sqrt(x + 1);
                        })).ToArray()
                        : [];

                    var plan = new List<(string Group, string Email)>();
                    foreach (var group in groups)
                    {
                        for (var i = 0; i < 300; i++)
                        {
                            var email = $"d11c-{Guid.NewGuid():N}@example.com";
                            var seeded = group.Replace("-ticket", "").Replace("-active-code", "");
                            if (seeded is "confirmed") await SeedAsync(email, "hashed:password");
                            if (seeded is "unconfirmed") await SeedAsync(email, "hashed:password", confirmed: false);
                            if (group.EndsWith("-ticket", StringComparison.Ordinal) || group.EndsWith("-active-code", StringComparison.Ordinal))
                            {
                                await using var issuing = new SignInSet(pooled, enabled);
                                Assert.NotNull(await issuing.MailedCodeAsync(email));
                            }

                            plan.Add((group, email));
                        }
                    }

                    var times = new Dictionary<string, List<double>>();
                    foreach (var (group, email) in plan.OrderBy(_ => random.Next()))
                    {
                        IInterceptor[] interceptors = group == "delayed" ? [new DelayedCodeStatement(TimeSpan.FromMilliseconds(20))] : [];
                        await using var set = new SignInSet(pooled, enabled, null, null, interceptors);
                        var timer = Stopwatch.StartNew();
                        try
                        {
                            await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, new string('9', EmailSignInCodes.Length)), default);
                        }
                        catch (CustomException)
                        {
                        }

                        timer.Stop();
                        if (!times.TryGetValue(group, out var list)) times[group] = list = [];
                        list.Add(timer.Elapsed.TotalMilliseconds);
                    }

                    stop.Cancel();
                    await Task.WhenAll(busy);

                    lines.Add($"run flag={(enabled ? "on" : "off")} load={(load ? "background" : "idle")}:");
                    foreach (var group in groups.Skip(1))
                    {
                        var d = Difference(times[group], times["absent"], random);
                        var verdict = Verdict(d);
                        lines.Add($"  {group} vs absent: median {d.Median:F1} ms [{d.MedianLow:F1}; {d.MedianHigh:F1}], p95 {d.P95:F1} ms "
                            + $"[{d.P95Low:F1}; {d.P95High:F1}] => {verdict}");
                        failed |= group == "delayed" ? verdict != "outside" : verdict != "inside";
                    }
                }
            }
        }
        finally
        {
            SignInSet.Keys.Value = null;
        }

        lines.Add(failed ? "D11-code result: NOT PASSED (see the groups above)" : "D11-code result: PASSED");
        WriteResult("FRTECH_TEST_TIMING", lines);
        Assert.False(failed, string.Join(Environment.NewLine, lines));
    }

    private static void WriteResult(string variable, List<string> lines)
    {
        var path = Environment.GetEnvironmentVariable(variable + "_OUT");
        if (!string.IsNullOrEmpty(path)) File.WriteAllLines(path, lines);
    }
}
