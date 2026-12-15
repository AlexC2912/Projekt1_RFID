// RfidLab – testværktøj til Impinj R700 + Beontag Setter M830 (Impinj M830-chip)
// Mål: .NET 11. Kør med: dotnet run -- <reader-host> <kommando> [--option værdi ...]
//
// Læseren har to interfaces, og kun ét kan være aktivt ad gangen:
//
//  LLRP-kommandoer (Octane SDK) – læseren skal stå i "Impinj LLRP Interface":
//   inventory     Læs alle tags, vis EPC/TID/RSSI, log til CSV.
//                 [--seconds 10] [--power 20] [--csv fil.csv] [--label tekst]
//   status        Vis tagets konfigurationsord (SR, M, A).       --epc <EPC> [--pwd <8 hex>]
//   set-password  Sæt access password (= kill password på M830).  --epc <EPC> --new-pwd <8 hex> [--pwd]
//   sr-on/sr-off  Short range til/fra (vedvarende).               --epc <EPC> --pwd <8 hex ≠ 0>
//   write-epc     Skriv nyt EPC (samme længde).                   --epc <EPC> --new-epc <hex> [--pwd]
//   kill          Dræb tagget PERMANENT (bekræftelse kræves).     --epc <EPC> --pwd <8 hex ≠ 0>
//   scan [n]      Måling i samme format som R200's "scan": n polls (default 100), læserate og RSSI-statistik
//                 + en CSV-linje til regnearket. [--epc <EPC>] [--power 20] [--freq 866.3] [--poll-ms 150]
//                 [--gain <dBi> --cable-loss <dB>] tilføjer EIRP som sidste kolonne.
//
//  Frekvensbånd (alle kommandoer): --band low (default) | --band high
//   low  = ETSI lower band 865–868 MHz, 2 W ERP, kanaler 865.7 866.3 866.9 867.5
//   high = ETSI upper band 915–921 MHz, 4 W ERP, kanaler 916.3 917.5 918.7 (EU 2018/1538 + 2022/172)
//   Læserens REGION skal stå i samme bånd. Skift den med kommandoen "region" (eller i web-UI'et).
//
//  region        Vis læserens region og de regioner, den kan skifte til (via SSH/RShell).
//  region <nr>   Skift region og genstart læseren (ca. 1–3 min). Kræver $R700_PASS (samme login som web-UI'et).
//   Med --gain kontrolleres, at ERP ikke overstiger båndets grænse.
//
//  REST-kommandoer (Impinj IoT Device Interface) – læseren skal stå i "Impinj IoT Device Interface":
//   pm-on         Slå Impinj Protected Mode TIL. PIN = access password.
//                 --epc <EPC> --pin <8 hex> [--pwd <nuværende, default 00000000>] [--short-range]
//   pm-off        Slå Protected Mode FRA.                         --epc <EPC> --pin <8 hex> [--new-pwd <8 hex>] [--short-range]
//   pm-read       Inventory der KUN viser beskyttede tags med PIN. --pin <8 hex> [--seconds] [--csv] [--label]
//   rest-inventory  Almindelig inventory via REST (uden PIN) – viser at beskyttede tags er usynlige.
//   pm-scan [n]   Som scan, men via REST med PIN, så et tag i Protected Mode kan måles.  --pin <8 hex> [--epc]
//
//  Fælles:
//   interface     Vis aktivt interface, eller skift: interface llrp | interface rest
//
//  REST-kommandoerne bruger læserens web-login: brugernavn root (eller $R700_USER) og password fra $R700_PASS.
//
// M830 Reserved-hukommelse (Impinj M830/M850 datasheet, afsnit 4.8):
//   word 0-1 kill password (delt med access password) · word 2-3 access password
//   word 4   SR = bit 4Bh (0x0010), M = bit 4Ch (0x0008, kun én skrivning!), A = bit 4Fh (0x0001)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Impinj.OctaneSdk;

namespace RfidLab
{
    class Program
    {
        const ushort WORD_ACCESS_PWD = 2;
        const ushort WORD_CONFIG = 4;
        const ushort SR_MASK = 0x0010;
        const ushort M_MASK = 0x0008;
        const ushort A_MASK = 0x0001;

        static readonly HashSet<string> RestCommands =
            new HashSet<string> { "pm-on", "pm-off", "pm-read", "pm-scan", "rest-inventory", "interface" };

        static readonly ImpinjReader reader = new ImpinjReader();

        // ETSI EN 302 208: lower band 2 W ERP (33,0 dBm), upper band 4 W ERP (36,0 dBm)
        sealed record Band(string Name, string Label, double MinMhz, double MaxMhz, double[] Channels,
                           double DefaultFreq, double MaxErpDbm, int RestRfMode);

        static readonly Band LowBand = new Band("low", "ETSI lower band 865–868 MHz, maks. 2 W ERP",
            865, 868, new[] { 865.7, 866.3, 866.9, 867.5 }, 866.3, 33.0, 5);
        static readonly Band HighBand = new Band("high", "ETSI upper band 915–921 MHz, maks. 4 W ERP",
            915, 921, new[] { 916.3, 917.5, 918.7 }, 917.5, 36.0, 1310);

        static Band band = LowBand;

        static Band ChooseBand(Dictionary<string, string> opt)
        {
            string? b = Get(opt, "band")?.ToLowerInvariant();
            if (b == null && Get(opt, "freq") != null)     // intet --band: udled båndet af --freq
                return GetDouble(opt, "freq", 0) > 900 ? HighBand : LowBand;
            return b switch
            {
                null or "low" or "lav" or "lb" => LowBand,
                "high" or "høj" or "hoj" or "hb" or "upper" => HighBand,
                _ => throw new Exception("--band skal være low eller high.")
            };
        }

        static double ChooseFreq(Dictionary<string, string> opt)
        {
            double f = GetDouble(opt, "freq", band.DefaultFreq);
            if (!band.Channels.Any(c => Math.Abs(c - f) < 0.01))
                throw new Exception($"{f.ToString("F1", CultureInfo.InvariantCulture)} MHz er ikke en lovlig kanal i {band.Label}. " +
                    "Vælg en af: " + string.Join(", ", band.Channels.Select(c => c.ToString("F1", CultureInfo.InvariantCulture))) + " MHz.");
            return f;
        }

        /// Stopper, hvis ERP (effekt + antenneforstærkning − kabeltab − 2,15 dB) overstiger båndets grænse.
        static void CheckLegalPower(double power)
        {
            if (ScanStats.GainDbi is not double g)
            {
                Console.WriteLine($"Bånd: {band.Label}. (Tilføj --gain <dBi> for at kontrollere, at ERP er lovlig.)");
                return;
            }
            double erp = power + g - ScanStats.CableLossDb - 2.15;
            Console.WriteLine($"Bånd: {band.Label}. ERP: {erp.ToString("F2", CultureInfo.InvariantCulture)} dBm " +
                              $"(grænse {band.MaxErpDbm.ToString("F1", CultureInfo.InvariantCulture)} dBm).");
            if (erp > band.MaxErpDbm + 0.005)
            {
                double maxPower = band.MaxErpDbm - g + ScanStats.CableLossDb + 2.15;
                throw new Exception($"Ulovligt høj effekt: ERP {erp:F2} dBm > {band.MaxErpDbm:F1} dBm. " +
                    $"Brug højst --power {Math.Floor(maxPower * 4) / 4:F2} med denne antenne og dette kabeltab.");
            }
        }

        // Tilstand for den igangværende LLRP tag-operation
        static readonly object opLock = new object();
        static List<TagOpResult> opResults = new List<TagOpResult>();
        static uint opSequenceId;
        static int opExpected;
        static ManualResetEventSlim opDone = new ManualResetEventSlim(false);

        static int Main(string[] args)
        {
            if (args.Length < 2) { Usage(); return 1; }

            string host = args[0];
            string cmd = args[1].ToLowerInvariant();
            Dictionary<string, string> opt;
            string? positional;
            try { (opt, positional) = ParseOptions(args.Skip(2).ToArray()); }
            catch (ArgumentException e) { Console.Error.WriteLine(e.Message); Usage(); return 1; }

            double power = GetDouble(opt, "power", 20.0);
            if (Get(opt, "gain") != null) ScanStats.GainDbi = GetDouble(opt, "gain", 0);
            ScanStats.CableLossDb = GetDouble(opt, "cable-loss", 0);
            if (cmd == "region") return RunRegion(host, positional);

            try
            {
                // R700 indstiller sendeeffekt i trin på 0,25 dB (datablad). Andre værdier afvises af læseren.
                if (Math.Abs(power * 4 - Math.Round(power * 4)) > 1e-6)
                {
                    var ci = CultureInfo.InvariantCulture;
                    throw new Exception($"--power skal være et multiplum af 0,25 dB. Brug fx " +
                        $"{(Math.Floor(power * 4) / 4).ToString("0.00", ci)} eller {(Math.Ceiling(power * 4) / 4).ToString("0.00", ci)}.");
                }
                band = ChooseBand(opt);
                if (cmd != "interface") CheckLegalPower(power);
            }
            catch (Exception e) { Console.Error.WriteLine($"Fejl: {e.Message}"); return 1; }

            if (RestCommands.Contains(cmd))
            {
                rfMode = band.RestRfMode;
                if (Get(opt, "rf-mode") is string m) rfMode = int.Parse(m, CultureInfo.InvariantCulture);
                ImpinjRest.RawEvents = opt.ContainsKey("raw");
                return RunRest(host, cmd, opt, positional, power);
            }
            return RunLlrp(host, cmd, opt, positional, power);
        }

        // ================================================================ Region via SSH (RShell)

        /// Viser eller skifter læserens region med RShell-kommandoerne "show system region" og
        /// "config system region <nr>". Et regionsskift kræver genstart (RShell-status 14).
        static int RunRegion(string host, string? target)
        {
            string user = Environment.GetEnvironmentVariable("R700_USER") ?? "root";
            string? pass = Environment.GetEnvironmentVariable("R700_PASS");
            if (string.IsNullOrEmpty(pass))
            {
                Console.Error.WriteLine("Sæt læserens password først:  export R700_PASS='dit-password'");
                return 1;
            }
            try
            {
                using var ssh = new Renci.SshNet.SshClient(host, user, pass);
                ssh.Connect();
                using var sh = ssh.CreateShellStream("rshell", 200, 50, 0, 0, 8192);
                var prompt = new Regex(@">\s?\z");   // RShell-prompten (fx "> ") står sidst i bufferen
                sh.Expect(prompt, TimeSpan.FromSeconds(15));
                string Run(string c)
                {
                    sh.WriteLine(c);
                    return sh.Expect(prompt, TimeSpan.FromSeconds(20)) ?? "";
                }

                Console.WriteLine("Læserens region (show system region):");
                Console.WriteLine(Run("show system region"));
                if (target == null)
                {
                    Console.WriteLine("Skift med:  dotnet run -- " + host + " region <nr>   (nr fra listen ovenfor)");
                    return 0;
                }

                string res = Run($"config system region {target}");
                Console.WriteLine(res);
                var m = Regex.Match(res, @"Status=\W?(\d+)");
                int status = m.Success ? int.Parse(m.Groups[1].Value) : -1;
                if (status == 0) { Console.WriteLine("Læseren står allerede i den region. Ingen genstart nødvendig."); return 0; }
                if (status == 8) { Console.Error.WriteLine("Regionen er ikke tilgængelig på denne læser (Permission-Denied)."); return 2; }
                if (status == 3) { Console.Error.WriteLine("Ugyldigt regionsnummer. Kør 'region' uden nummer for at se listen."); return 2; }
                if (status != 14) { Console.Error.WriteLine("Uventet svar fra læseren – se output ovenfor."); return 2; }

                Console.WriteLine("Regionen er ændret. Genstarter læseren ...");
                sh.WriteLine("reboot");
                Thread.Sleep(2000);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"SSH-fejl: {e.Message}");
                Console.Error.WriteLine("Skift i stedet region i web-UI'et: Change Region → vælg → Reboot.");
                return 2;
            }

            // Vent på, at læseren går ned og kommer op igen (port 22 = SSH)
            WaitForPort(host, 22, up: false, TimeSpan.FromSeconds(90));
            if (!WaitForPort(host, 22, up: true, TimeSpan.FromMinutes(4)))
            {
                Console.Error.WriteLine("Læseren svarede ikke inden for 4 min. Tjek strøm og netværk.");
                return 2;
            }
            Console.WriteLine("Læseren er oppe igen. Vent ca. 20 s, før du starter en måling.");
            return 0;
        }

        static bool WaitForPort(string host, int port, bool up, TimeSpan timeout)
        {
            var end = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < end)
            {
                bool open;
                try
                {
                    using var tcp = new System.Net.Sockets.TcpClient();
                    open = tcp.ConnectAsync(host, port).Wait(TimeSpan.FromSeconds(2)) && tcp.Connected;
                }
                catch { open = false; }
                if (open == up) return true;
                Console.Write(".");
                Thread.Sleep(3000);
            }
            Console.WriteLine();
            return false;
        }

        // ================================================================ LLRP (Octane SDK)

        static int RunLlrp(string host, string cmd, Dictionary<string, string> opt, string? positional, double power)
        {
            try
            {
                Console.WriteLine($"Forbinder til {host} via LLRP ...");
                try { reader.Connect(host); }
                catch (OctaneSdkException e)
                {
                    Console.Error.WriteLine($"Kunne ikke forbinde via LLRP: {e.Message}");
                    Console.Error.WriteLine("Står læseren i IoT Device Interface? Kør: dotnet run -- " + host + " interface llrp");
                    return 2;
                }
                reader.TagOpComplete += OnTagOpComplete;
                CheckReaderRegion();
                double? freq = cmd == "scan" ? ChooseFreq(opt) : null;
                ApplySettings(power, freq);
                Console.WriteLine($"Forbundet. Sendeeffekt {power:F2} dBm på antenneport 1" +
                                  (freq is double f0 ? $", fast frekvens {f0:F3} MHz.\n" : ".\n"));

                switch (cmd)
                {
                    case "inventory":
                        Inventory(GetDouble(opt, "seconds", 10), Get(opt, "csv"), Get(opt, "label") ?? "", power);
                        break;
                    case "scan":
                        Scan(ParsePolls(positional), (int)GetDouble(opt, "poll-ms", 150), freq!.Value, power, Get(opt, "epc"));
                        break;
                    case "status":
                        Status(Require(opt, "epc"), Get(opt, "pwd"));
                        break;
                    case "set-password":
                        SetPassword(Require(opt, "epc"), Get(opt, "pwd"), Require(opt, "new-pwd"));
                        break;
                    case "sr-on":
                        SetShortRange(Require(opt, "epc"), Require(opt, "pwd"), true);
                        break;
                    case "sr-off":
                        SetShortRange(Require(opt, "epc"), Require(opt, "pwd"), false);
                        break;
                    case "write-epc":
                        WriteEpc(Require(opt, "epc"), Get(opt, "pwd"), Require(opt, "new-epc"));
                        break;
                    case "kill":
                        Kill(Require(opt, "epc"), Require(opt, "pwd"));
                        break;
                    default:
                        Console.Error.WriteLine($"Ukendt kommando: {cmd}");
                        Usage();
                        return 1;
                }
                return 0;
            }
            catch (OctaneSdkException e)
            {
                Console.Error.WriteLine($"Octane SDK-fejl: {e.Message}");
                return 2;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Fejl: {e.Message}");
                return 3;
            }
            finally
            {
                if (reader.IsConnected)
                {
                    try { reader.Stop(); } catch { /* læseren kørte ikke */ }
                    reader.Disconnect();
                }
            }
        }

        /// Tjekker, at læserens region har kanaler i det valgte bånd (regionen sættes i web-UI'et).
        static void CheckReaderRegion()
        {
            FeatureSet fs = reader.QueryFeatureSet();
            var freqs = fs.TxFrequencies;
            Console.WriteLine($"Læserens region: {fs.CommunicationsStandard}");
            if (freqs != null && freqs.Count > 0 && !freqs.Any(f => f >= band.MinMhz && f <= band.MaxMhz))
                throw new Exception($"Læserens region har ingen kanaler i {band.Label}. " +
                    $"Den tilbyder: {string.Join(", ", freqs.Select(f => f.ToString("F1", CultureInfo.InvariantCulture)))} MHz. " +
                    "Skift region i læserens web-UI (eller brug det andet --band).");
        }

        static void ApplySettings(double powerDbm, double? freqMhz = null)
        {
            Settings s = reader.QueryDefaultSettings();
            s.Report.Mode = ReportMode.Individual;
            s.Report.IncludeAntennaPortNumber = true;
            s.Report.IncludePeakRssi = true;
            s.Report.IncludeFastId = true;      // M830 understøtter FastID → TID kommer med i hver aflæsning
            s.Report.IncludeChannel = true;
            s.Report.IncludeFirstSeenTime = true;   // læserens tidsstempel pr. aflæsning (bruges af scan)

            // Gen2-inventory: session 1 + dual target får tagget til at svare igen og igen, mens det ligger stille.
            // (Med single target i session 2/3 tier et tag stille efter første læsning, så længe det har strøm.)
            s.Session = 1;
            s.SearchMode = SearchMode.DualTarget;
            s.TagPopulationEstimate = 4;

            s.Antennas.DisableAll();
            var ant = s.Antennas.GetAntenna(1);
            ant.IsEnabled = true;
            ant.TxPowerInDbm = powerDbm;
            ant.MaxRxSensitivity = true;

            if (freqMhz is double f)   // fast kanal ligesom "ch 6" på R200
            {
                s.TxFrequenciesInMhz.Clear();
                s.TxFrequenciesInMhz.Add(f);
            }

            reader.ApplySettings(s);
        }

        static void Inventory(double seconds, string? csvPath, string label, double power)
        {
            var stats = new Dictionary<string, (int count, double maxRssi, string tid)>();
            using var csv = CsvLog.Open(csvPath);

            reader.TagsReported += (sender, report) =>
            {
                foreach (Tag t in report)
                {
                    string epc = t.Epc.ToHexString();
                    string tid = t.IsFastIdPresent ? t.Tid.ToHexString() : "";
                    double rssi = t.PeakRssiInDbm;
                    lock (stats)
                    {
                        Count(stats, epc, rssi, tid);
                        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  EPC {epc}  RSSI {rssi,6:F1} dBm  ant {t.AntennaPortNumber}");
                        csv?.Row(label, power, epc, tid, rssi, t.AntennaPortNumber, t.ChannelInMhz);
                    }
                }
            };

            Console.WriteLine($"Inventory i {seconds} s ...");
            reader.Start();
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            reader.Stop();
            PrintSummary(stats, csvPath);
        }

        /// R200-kompatibel måling: tiden deles i n "polls" á pollMs. En poll tæller som en læsning,
        /// hvis tagget svarede mindst én gang i det vindue; RSSI pr. poll = højeste RSSI i vinduet.
        static void Scan(int polls, int pollMs, double freq, double power, string? targetEpc)
        {
            var scan = new ScanStats(polls, pollMs, targetEpc);
            reader.TagsReported += (sender, report) =>
            {
                foreach (Tag t in report)
                    scan.Add(t.Epc.ToHexString(), t.PeakRssiInDbm,
                             t.IsFirstSeenTimePresent ? (long?)(long)t.FirstSeenTime.Utc : null);
            };
            Console.WriteLine($"Scanner {polls} polls á {pollMs} ms ...");
            reader.Start();     // returnerer først, når læseren har startet inventory
            scan.Begin();
            Thread.Sleep(polls * pollMs + 1000);   // + 1 s, så de sidste aflæsninger når frem
            reader.Stop();
            scan.Print(freq.ToString("F3", CultureInfo.InvariantCulture), power);
        }

        static int ParsePolls(string? positional)
        {
            int n = positional == null ? 100 : int.Parse(positional, CultureInfo.InvariantCulture);
            if (n < 1 || n > 500) throw new Exception("Antal polls skal være mellem 1 og 500 (som på R200).");
            return n;
        }

        static void Status(string epc, string? pwd) => PrintConfig(ReadConfigWord(epc, pwd));

        static void SetPassword(string epc, string? oldPwd, string newPwd)
        {
            CheckPwd(newPwd);
            Console.WriteLine("OBS: På M830 er access og kill password ét og samme. Skriv det ned!");
            var write = new TagWriteOp
            {
                MemoryBank = MemoryBank.Reserved,
                WordPointer = WORD_ACCESS_PWD,
                Data = TagData.FromHexString(newPwd),
                AccessPassword = Pwd(oldPwd)
            };
            var res = RunOps(epc, write).OfType<TagWriteOpResult>().Single();
            if (res.Result != WriteResultStatus.Success)
                throw new Exception($"Kunne ikke skrive password: {res.Result}");
            Console.WriteLine($"Password sat til {newPwd.ToUpperInvariant()} ({res.NumWordsWritten} words skrevet).");
        }

        static void SetShortRange(string epc, string pwd, bool on)
        {
            CheckPwd(pwd);
            if (Convert.ToUInt32(pwd, 16) == 0)
                throw new Exception("SR kan kun ændres med et access password ≠ 0. Kør set-password først.");

            ushort before = ReadConfigWord(epc, pwd);
            ushort after = on ? (ushort)(before | SR_MASK) : (ushort)(before & ~SR_MASK);
            Console.Write("Før:   "); PrintConfig(before);

            if (after == before)
            {
                Console.WriteLine($"Short range er allerede {(on ? "TIL" : "FRA")} – intet at gøre.");
                return;
            }

            var write = new TagWriteOp
            {
                MemoryBank = MemoryBank.Reserved,
                WordPointer = WORD_CONFIG,
                Data = TagData.FromHexString(after.ToString("X4")),
                AccessPassword = Pwd(pwd)
            };
            var res = RunOps(epc, write).OfType<TagWriteOpResult>().Single();
            if (res.Result != WriteResultStatus.Success)
                throw new Exception($"Skrivning af konfigurationsord fejlede: {res.Result}");

            Console.Write("Efter: "); PrintConfig(ReadConfigWord(epc, pwd));
            Console.WriteLine(on
                ? "Short range er TIL (vedvarende). Tagget svarer nu kun tæt på antennen (~1/10 af normal rækkevidde)."
                : "Short range er FRA. Tagget har normal rækkevidde igen.");
        }

        static void WriteEpc(string epc, string? pwd, string newEpc)
        {
            newEpc = newEpc.Replace(" ", "");
            if (newEpc.Length != epc.Length || newEpc.Length % 4 != 0)
                throw new Exception($"Nyt EPC skal have samme længde som det nuværende ({epc.Length} hex-tegn).");
            var write = new TagWriteOp
            {
                MemoryBank = MemoryBank.Epc,
                WordPointer = WordPointers.Epc,
                Data = TagData.FromHexString(newEpc),
                AccessPassword = Pwd(pwd)
            };
            var res = RunOps(epc, write).OfType<TagWriteOpResult>().Single();
            if (res.Result != WriteResultStatus.Success)
                throw new Exception($"Skrivning af EPC fejlede: {res.Result}");
            Console.WriteLine($"EPC ændret: {epc} → {newEpc.ToUpperInvariant()}");
        }

        static void Kill(string epc, string pwd)
        {
            CheckPwd(pwd);
            if (Convert.ToUInt32(pwd, 16) == 0)
                throw new Exception("M830 udfører ikke kill med password 0. Kør set-password først.");

            Console.Write($"Tagget {epc} bliver PERMANENT ubrugeligt. Skriv KILL for at fortsætte: ");
            if (Console.ReadLine()?.Trim() != "KILL") { Console.WriteLine("Afbrudt."); return; }

            var kill = new TagKillOp { KillPassword = TagData.FromHexString(pwd) };
            var res = RunOps(epc, kill).OfType<TagKillOpResult>().Single();
            Console.WriteLine(res.Result == KillResultStatus.Success
                ? "Tagget er dræbt. Kør inventory for at bekræfte, at det ikke længere svarer."
                : $"Kill fejlede: {res.Result} (forkert password giver samme fejl som password 0).");
        }

        static ushort ReadConfigWord(string epc, string? pwd)
        {
            var read = new TagReadOp
            {
                MemoryBank = MemoryBank.Reserved,
                WordPointer = WORD_CONFIG,
                WordCount = 1,
                AccessPassword = Pwd(pwd)
            };
            var res = RunOps(epc, read).OfType<TagReadOpResult>().Single();
            if (res.Result != ReadResultStatus.Success)
                throw new Exception($"Kunne ikke læse konfigurationsord: {res.Result} (forkert password?)");
            return Convert.ToUInt16(res.Data.ToHexString().Replace(" ", ""), 16);
        }

        static void PrintConfig(ushort w)
        {
            bool sr = (w & SR_MASK) != 0, m = (w & M_MASK) != 0, a = (w & A_MASK) != 0;
            Console.WriteLine($"word4=0x{w:X4}  SR={(sr ? 1 : 0)} ({(sr ? "short range" : "normal range")})  " +
                              $"M={(m ? 1 : 0)} ({(m ? "M850-map" : "M830-map, 128-bit EPC")})  A={(a ? 1 : 0)}");
        }

        /// Kører én eller flere operationer på det tag, der har det givne EPC, og venter på resultatet.
        static List<TagOpResult> RunOps(string epc, params TagOp[] ops)
        {
            var seq = new TagOpSequence();
            foreach (var op in ops) seq.Ops.Add(op);
            seq.SequenceStopTrigger = SequenceTriggerType.ExecutionCount;
            seq.ExecutionCount = 1;
            seq.TargetTag.MemoryBank = MemoryBank.Epc;
            seq.TargetTag.BitPointer = BitPointers.Epc;
            seq.TargetTag.Data = epc.Replace(" ", "");

            lock (opLock)
            {
                opResults = new List<TagOpResult>();
                opSequenceId = seq.Id;
                opExpected = ops.Length;
                opDone = new ManualResetEventSlim(false);
            }

            reader.AddOpSequence(seq);
            reader.Start();
            bool ok = opDone.Wait(TimeSpan.FromSeconds(5));
            reader.Stop();
            reader.DeleteAllOpSequences();

            if (!ok)
                throw new TimeoutException("Intet svar inden for 5 s. Tjek EPC, afstand til antennen " +
                                           "(short range!), at tagget ikke er dræbt eller i Protected Mode.");
            lock (opLock) return new List<TagOpResult>(opResults);
        }

        static void OnTagOpComplete(ImpinjReader sender, TagOpReport report)
        {
            lock (opLock)
            {
                foreach (TagOpResult r in report)
                    if (r.SequenceId == opSequenceId) opResults.Add(r);
                if (opResults.Count >= opExpected) opDone.Set();
            }
        }

        // ================================================================ REST (IoT Device Interface)

        static int RunRest(string host, string cmd, Dictionary<string, string> opt, string? positional, double power)
        {
            try
            {
                using var rest = new ImpinjRest(host);
                switch (cmd)
                {
                    case "interface":
                        rest.Interface(positional).GetAwaiter().GetResult();
                        return 0;

                    case "pm-on":
                    {
                        string epc = Require(opt, "epc"), pin = Require(opt, "pin");
                        string oldPwd = Get(opt, "pwd") ?? "00000000";
                        CheckPwd(pin); CheckPwd(oldPwd);
                        if (Convert.ToUInt32(pin, 16) == 0) throw new Exception("PIN må ikke være 00000000.");
                        bool sr = opt.ContainsKey("short-range");
                        Console.WriteLine($"Slår Protected Mode TIL på {epc} med PIN {pin.ToUpperInvariant()}" +
                                          (sr ? " og short range TIL." : " (short range sættes FRA – tilføj --short-range for at have begge dele)."));
                        Console.WriteLine("OBS: PIN'en bliver tagets access password – og dermed også kill password på M830.");
                        var cfg = RestAntennaConfig(power, epc);
                        cfg["tagAccessPasswordHex"] = oldPwd;
                        cfg["tagAccessPasswordWriteHex"] = pin.ToUpperInvariant();
                        cfg["tagSecurityModesWrite"] = new Dictionary<string, object> { ["protected"] = true, ["shortRange"] = sr };
                        rest.RunInventory(cfg, GetDouble(opt, "seconds", 3), null, "", power).GetAwaiter().GetResult();
                        Console.WriteLine("\nTjek: kør 'rest-inventory' – tagget må IKKE dukke op. Kør 'pm-read --pin ...' – nu skal det.");
                        return 0;
                    }

                    case "pm-off":
                    {
                        string epc = Require(opt, "epc"), pin = Require(opt, "pin");
                        CheckPwd(pin);
                        bool sr = opt.ContainsKey("short-range");
                        var cfg = RestAntennaConfig(power, epc);
                        cfg["protectedModePinHex"] = pin.ToUpperInvariant();
                        cfg["tagAccessPasswordHex"] = pin.ToUpperInvariant();
                        if (Get(opt, "new-pwd") is string np) { CheckPwd(np); cfg["tagAccessPasswordWriteHex"] = np.ToUpperInvariant(); }
                        cfg["tagSecurityModesWrite"] = new Dictionary<string, object> { ["protected"] = false, ["shortRange"] = sr };
                        Console.WriteLine($"Slår Protected Mode FRA på {epc}" + (sr ? " (short range TIL)." : " (short range FRA)."));
                        rest.RunInventory(cfg, GetDouble(opt, "seconds", 3), null, "", power).GetAwaiter().GetResult();
                        return 0;
                    }

                    case "pm-read":
                    {
                        string pin = Require(opt, "pin");
                        CheckPwd(pin);
                        var cfg = RestAntennaConfig(power, null, fastId: true);
                        cfg["protectedModePinHex"] = pin.ToUpperInvariant();
                        Console.WriteLine($"Inventory af beskyttede tags med PIN {pin.ToUpperInvariant()} ...");
                        rest.RunInventory(cfg, GetDouble(opt, "seconds", 10), Get(opt, "csv"), Get(opt, "label") ?? "", power)
                            .GetAwaiter().GetResult();
                        return 0;
                    }

                    case "pm-scan":
                    {
                        string pin = Require(opt, "pin");
                        CheckPwd(pin);
                        int polls = ParsePolls(positional), pollMs = (int)GetDouble(opt, "poll-ms", 150);
                        var cfg = RestAntennaConfig(power, null, fastId: true);
                        cfg["protectedModePinHex"] = pin.ToUpperInvariant();
                        var scan = new ScanStats(polls, pollMs, Get(opt, "epc"));
                        Console.WriteLine($"Scanner {polls} polls á {pollMs} ms via REST med PIN {pin.ToUpperInvariant()} ...");
                        rest.Stream(cfg, scan).GetAwaiter().GetResult();
                        scan.Print("-", power);   // REST-interfacet frekvenshopper; frekvens kan ikke låses her
                        return 0;
                    }

                    case "rest-inventory":
                    {
                        var cfg = RestAntennaConfig(power, null, fastId: true);
                        Console.WriteLine("Almindelig inventory via REST (beskyttede tags burde være usynlige) ...");
                        rest.RunInventory(cfg, GetDouble(opt, "seconds", 10), Get(opt, "csv"), Get(opt, "label") ?? "", power)
                            .GetAwaiter().GetResult();
                        return 0;
                    }
                }
                return 1;
            }
            catch (RestException e)
            {
                Console.Error.WriteLine(e.Message);
                return 4;
            }
            catch (HttpRequestException e)
            {
                Console.Error.WriteLine($"Kunne ikke nå læserens REST-API: {e.Message}");
                Console.Error.WriteLine("Tjek at HTTPS er slået til i web-UI'et, og at værtsnavnet er rigtigt.");
                return 4;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Fejl: {e.Message}");
                return 3;
            }
        }

        // RF-mode afhænger af båndet (sættes i Main ud fra --band, kan overskrives med --rf-mode):
        //  lower band: 5 (Max Miller). Andre: 204, 227, 245, 246, 288, 290 (mest følsom), 1210-1212, 5227, 5245, 5246
        //  upper band: 1310 (autoset). Andre: 301, 322, 340, 341, 380, 381, 1311, 1312, 5322, 5340, 5341 (Gen2X)
        static int rfMode = 5;

        static Dictionary<string, object> RestAntennaConfig(double power, string? epc, bool fastId = false)
        {
            var c = new Dictionary<string, object>
            {
                ["antennaPort"] = 1,
                ["rfMode"] = rfMode,                      // påkrævet af læserens REST-skema
                ["transmitPowerCdbm"] = (int)Math.Round(power * 100),
                ["inventorySession"] = 1,
                ["inventorySearchMode"] = "dual-target",
                ["estimatedTagPopulation"] = 4,
                ["fastId"] = fastId ? "enabled" : "disabled"   // FastID = TID med i hvert svar
            };
            if (epc != null)   // kun det valgte tag påvirkes
            {
                c["filtering"] = new Dictionary<string, object>
                {
                    ["filters"] = new object[]
                    {
                        new Dictionary<string, object>
                        {
                            ["action"] = "include",
                            ["tagMemoryBank"] = "epc",
                            ["bitOffset"] = 32,
                            ["mask"] = epc.Replace(" ", "").ToUpperInvariant()
                        }
                    }
                };
            }
            return c;
        }

        // ================================================================ fælles hjælpere

        static void Count(Dictionary<string, (int count, double maxRssi, string tid)> stats, string epc, double rssi, string tid)
        {
            stats.TryGetValue(epc, out var st);
            stats[epc] = (st.count + 1, st.count == 0 ? rssi : Math.Max(st.maxRssi, rssi), tid);
        }

        static void PrintSummary(Dictionary<string, (int count, double maxRssi, string tid)> stats, string? csvPath)
        {
            Console.WriteLine("\nOpsummering:");
            if (stats.Count == 0) Console.WriteLine("  Ingen tags set.");
            foreach (var kv in stats.OrderByDescending(k => k.Value.count))
                Console.WriteLine($"  EPC {kv.Key}  læst {kv.Value.count,5}×  max RSSI {kv.Value.maxRssi,6:F1} dBm  {kv.Value.tid}");
            if (csvPath != null) Console.WriteLine($"\nLogget til {csvPath}");
        }

        static TagData? Pwd(string? hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;
            CheckPwd(hex);
            return Convert.ToUInt32(hex, 16) == 0 ? null : TagData.FromHexString(hex);
        }

        static void CheckPwd(string hex)
        {
            if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, null, out _))
                throw new Exception($"Password/PIN skal være præcis 8 hex-tegn (32 bit), fik '{hex}'.");
        }

        /// --key værdi par; flag uden værdi (fx --short-range) får værdien "true"; ét løst ord gemmes som positional.
        static (Dictionary<string, string>, string?) ParseOptions(string[] a)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? positional = null;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].StartsWith("--"))
                {
                    string key = a[i].Substring(2);
                    if (i + 1 < a.Length && !a[i + 1].StartsWith("--")) d[key] = a[++i];
                    else d[key] = "true";
                }
                else if (positional == null) positional = a[i];
                else throw new ArgumentException($"Ugyldigt argument: {a[i]}");
            }
            return (d, positional);
        }

        static string? Get(Dictionary<string, string> o, string k) => o.TryGetValue(k, out var v) ? v : null;

        static string Require(Dictionary<string, string> o, string k) =>
            Get(o, k) ?? throw new Exception($"Mangler --{k}");

        static double GetDouble(Dictionary<string, string> o, string k, double def) =>
            o.TryGetValue(k, out var v) ? double.Parse(v.Replace(',', '.'), CultureInfo.InvariantCulture) : def;

        static void Usage()
        {
            Console.WriteLine(@"Brug: dotnet run -- <reader-host> <kommando> [--option værdi ...]

LLRP (læseren i 'Impinj LLRP Interface'):
  inventory       [--seconds 10] [--power 20] [--csv fil.csv] [--label tekst]
  status          --epc <EPC> [--pwd <8 hex>]
  set-password    --epc <EPC> --new-pwd <8 hex> [--pwd <nuværende>]
  sr-on | sr-off  --epc <EPC> --pwd <8 hex>
  write-epc       --epc <EPC> --new-epc <hex> [--pwd <8 hex>]
  kill            --epc <EPC> --pwd <8 hex>
  scan [n]        [--epc <EPC>] [--freq <MHz>] [--poll-ms 150]   (R200-format, n = polls, default 100)
                  [--gain 8.5 --cable-loss 0]  tilføjer EIRP som sidste kolonne i CSV-linjen

REST (læseren i 'Impinj IoT Device Interface', export R700_PASS=...):
  pm-on           --epc <EPC> --pin <8 hex> [--pwd <nuværende>] [--short-range]
  pm-off          --epc <EPC> --pin <8 hex> [--new-pwd <8 hex>] [--short-range]
  pm-read         --pin <8 hex> [--seconds 10] [--csv fil.csv] [--label tekst]
  rest-inventory  [--seconds 10] [--csv fil.csv] [--label tekst]
  pm-scan [n]     --pin <8 hex> [--epc <EPC>] [--poll-ms 150]     (R200-format med PIN)
  (alle REST-kommandoer: [--raw] viser rå JSON fra læseren, [--rf-mode 5]  – ETSI: 5 = Max Miller, 290 = mest følsom, 5246 = Gen2X)

Bånd (alle kommandoer):
  --band low      ETSI lower band, 2 W ERP: --freq 865.7 | 866.3 (default) | 866.9 | 867.5
  --band high     ETSI upper band, 4 W ERP: --freq 916.3 | 917.5 (default) | 918.7
  --gain <dBi> [--cable-loss <dB>]   stopper programmet, hvis ERP overstiger båndets grænse

Region (via SSH, kræver $R700_PASS):
  region          vis aktuel region og mulige regioner
  region <nr>     skift region og genstart læseren

Begge:
  interface       vis aktivt interface      interface llrp | interface rest   skift

Eksempel: dotnet run -- impinj-12-34-56.local inventory --seconds 5 --power 20");
        }
    }

    // ==================================================================== R200-kompatibel scan

    sealed class ScanStats
    {
        readonly int polls, pollMs;
        readonly string? target;
        readonly Dictionary<string, double?[]> perPoll = new Dictionary<string, double?[]>();
        readonly System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
        readonly Dictionary<string, int> rawReads = new Dictionary<string, int>();
        // Hver aflæsning: EPC, RSSI, læserens tidsstempel (µs) og ankomsttid på Mac'en (µs)
        readonly List<(string epc, double rssi, long? readerUs, long arrivalUs)> reads = new();
        long beginUs;
        static long NowUs() => (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / 10;
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        // Valgfrit: --gain <dBi> og --cable-loss <dB>. Når gain er sat, beregnes EIRP = effekt + gain − kabeltab,
        // og værdien tilføjes SIDST i CSV-linjen, så de første kolonner forbliver identiske med R200.
        public static double? GainDbi;
        public static double CableLossDb;

        public ScanStats(int polls, int pollMs, string? targetEpc)
        {
            this.polls = polls; this.pollMs = pollMs;
            target = targetEpc?.Replace(" ", "").ToUpperInvariant();
        }

        public long TotalMs => (long)polls * pollMs;
        public bool Done => sw.IsRunning && sw.ElapsedMilliseconds >= TotalMs + 1000;   // + 1 s til forsinkede aflæsninger
        public void Begin() { sw.Restart(); beginUs = NowUs(); }

        /// readerUs = læserens tidsstempel for aflæsningen (µs). Aflæsninger kommer i klumper over netværket,
        /// så vinduet bestemmes ud fra læserens tid, ikke ud fra hvornår data ankom til Mac'en.
        public void Add(string epc, double rssi, long? readerUs = null)
        {
            if (!sw.IsRunning) return;
            epc = epc.ToUpperInvariant();
            if (target != null && epc != target) return;
            lock (reads) reads.Add((epc, rssi, readerUs, NowUs()));
        }

        /// Fordeler aflæsningerne i polls. Læserens ur og Mac'ens ur er ikke synkrone, så forskellen
        /// estimeres som den mindste (ankomst − læsertid) – dvs. aflæsningen med kortest forsinkelse.
        void Bin()
        {
            long? offset = reads.Where(r => r.readerUs.HasValue)
                                .Select(r => (long?)(r.arrivalUs - r.readerUs!.Value)).Min();
            foreach (var r in reads)
            {
                long t = r.readerUs.HasValue && offset.HasValue ? r.readerUs.Value + offset.Value : r.arrivalUs;
                long idx = (t - beginUs) / 1000 / pollMs;
                if (idx < 0 || idx >= polls) continue;
                rawReads[r.epc] = rawReads.GetValueOrDefault(r.epc) + 1;
                if (!perPoll.TryGetValue(r.epc, out var arr)) perPoll[r.epc] = arr = new double?[polls];
                if (arr[idx] is not double old || r.rssi > old) arr[idx] = r.rssi;
            }
        }

        /// Udskriver i samme format som R200's scan-kommando.
        public void Print(string freq, double power)
        {
            lock (reads) Bin();
            string pw = power.ToString("F2", CI);
            Console.WriteLine($"\nFrekvens: {freq} MHz   Effekt: {pw} dBm   Polls: {polls}");
            string eirpCol = "";
            if (GainDbi is double g)
            {
                double eirp = power + g - CableLossDb;
                string se = eirp.ToString("F2", CI);
                Console.WriteLine($"EIRP: {se} dBm  (= {pw} dBm + {g.ToString("0.##", CI)} dBi antenne − {CableLossDb.ToString("0.##", CI)} dB kabel;" +
                                  $" ERP: {(eirp - 2.15).ToString("F2", CI)} dBm)");
                eirpCol = ";" + se;
            }

            var tags = perPoll.Keys.OrderBy(k => k).ToList();
            if (target != null && !tags.Contains(target)) tags.Add(target);
            if (tags.Count == 0)
            {
                Console.WriteLine("Ingen tags fundet.");
                Console.WriteLine($"CSV;{freq};{pw};-;0;{polls};0.0;-;-;-;-{eirpCol}");
                return;
            }

            foreach (string epc in tags)
            {
                var vals = perPoll.TryGetValue(epc, out var arr)
                    ? arr.Where(v => v.HasValue).Select(v => v!.Value).OrderBy(v => v).ToList()
                    : new List<double>();
                int n = vals.Count;
                string rate = (100.0 * n / polls).ToString("F1", CI);
                string spaced = string.Join(" ", Enumerable.Range(0, epc.Length / 2).Select(i => epc.Substring(i * 2, 2)));

                Console.WriteLine($"EPC: {spaced}");
                Console.WriteLine($"  Læsninger: {n}/{polls} ({rate} %)");
                if (n == 0)
                {
                    Console.WriteLine("  RSSI: - (ingen svar)");
                    Console.WriteLine($"CSV;{freq};{pw};{epc};0;{polls};0.0;-;-;-;-{eirpCol}");
                    continue;
                }
                double min = vals.First(), max = vals.Last(), mean = vals.Average();
                double median = n % 2 == 1 ? vals[n / 2] : (vals[n / 2 - 1] + vals[n / 2]) / 2;
                string sMin = min.ToString("0.#", CI), sMax = max.ToString("0.#", CI);
                string sMed = median.ToString("F1", CI), sMean = mean.ToString("F2", CI);
                Console.WriteLine($"  RSSI min: {sMin}  maks: {sMax}  median: {sMed}  gennemsnit: {sMean} dBm");
                int raw = rawReads.GetValueOrDefault(epc);
                Console.WriteLine($"  (Rå aflæsninger i alt: {raw}, {(raw * 1000.0 / TotalMs).ToString("F1", CI)} pr. sekund)");
                Console.WriteLine($"CSV;{freq};{pw};{epc};{n};{polls};{rate};{sMin};{sMax};{sMed};{sMean}{eirpCol}");
            }
        }
    }

    // ==================================================================== CSV-log

    sealed class CsvLog : IDisposable
    {
        readonly StreamWriter w;
        CsvLog(StreamWriter w) { this.w = w; }

        public static CsvLog? Open(string? path)
        {
            if (path == null) return null;
            bool newFile = !File.Exists(path) || new FileInfo(path).Length == 0;
            var w = new StreamWriter(path, append: true);
            if (newFile) w.WriteLine("timestamp,label,tx_power_dbm,epc,tid,rssi_dbm,antenna,channel_mhz");
            return new CsvLog(w);
        }

        public void Row(string label, double power, string epc, string tid, double rssi, int antenna, double? channel)
        {
            var ci = CultureInfo.InvariantCulture;
            w.WriteLine(string.Join(",", DateTime.Now.ToString("o"), label, power.ToString(ci), epc, tid,
                rssi.ToString(ci), antenna, channel?.ToString(ci) ?? ""));
        }

        public void Dispose() => w.Dispose();
    }

    // ==================================================================== REST-klient

    sealed class RestException : Exception { public RestException(string m) : base(m) { } }

    sealed class ImpinjRest : IDisposable
    {
        readonly HttpClient http;

        public ImpinjRest(string host)
        {
            // Læseren bruger et selvsigneret certifikat. Accepteres her – kun i laboratoriet!
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            };
            http = new HttpClient(handler)
            {
                BaseAddress = new Uri($"https://{host}/api/v1/"),
                Timeout = Timeout.InfiniteTimeSpan
            };
            string user = Environment.GetEnvironmentVariable("R700_USER") ?? "root";
            string? pass = Environment.GetEnvironmentVariable("R700_PASS");
            if (string.IsNullOrEmpty(pass))
                throw new RestException("Sæt læserens web-password først:  export R700_PASS='dit-password'");
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}")));
        }

        public void Dispose() => http.Dispose();

        async Task<string> Send(HttpMethod method, string path, object? body = null, CancellationToken ct = default)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body != null)
                req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req, ct);
            string text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                string hint = (int)resp.StatusCode switch
                {
                    401 => "Forkert brugernavn/password ($R700_USER / $R700_PASS).",
                    400 when text.Contains("rfMode") =>
                        "RF-mode passer ikke til læserens region. Står læseren i det bånd, du har valgt med --band? " +
                        "Ellers vælg en anden med --rf-mode (lower band fx 246/290, upper band fx 1310/5340).",
                    403 or 404 or 409 or 503 =>
                        "Står læseren i LLRP? Skift med: interface rest  (eller i web-UI'et → Change Interface).",
                    _ => ""
                };
                throw new RestException($"REST {method} /{path} gav {(int)resp.StatusCode}: {text}\n{hint}");
            }
            return text;
        }

        /// Viser aktivt interface, eller skifter til "llrp"/"rest".
        public async Task Interface(string? target)
        {
            if (target == null)
            {
                Console.WriteLine("Aktivt interface: " + await Send(HttpMethod.Get, "system/rfid/interface"));
                return;
            }
            target = target.ToLowerInvariant();
            if (target != "llrp" && target != "rest")
                throw new RestException("Brug: interface llrp  eller  interface rest");
            try
            {
                await Send(HttpMethod.Put, "system/rfid/interface", new Dictionary<string, string> { ["rfidInterface"] = target });
                Console.WriteLine($"Skifter til {target.ToUpperInvariant()}. Vent ca. 30 s før næste kommando.");
            }
            catch (RestException e)
            {
                throw new RestException(e.Message +
                    "\nKunne ikke skifte automatisk. Gør det i web-UI'et: https://<host> → Change Interface.");
            }
        }

        /// Kører inventory i polls × pollMs og giver hver aflæsning til scan (bruges af pm-scan).
        public async Task Stream(Dictionary<string, object> antennaConfig, ScanStats scan)
        {
            try { await Send(HttpMethod.Post, "profiles/stop"); } catch (RestException) { }
            await Send(HttpMethod.Post, "profiles/inventory/start",
                new Dictionary<string, object> { ["antennaConfigs"] = new object[] { antennaConfig } });
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(scan.TotalMs + 3000));
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "data/stream");
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                resp.EnsureSuccessStatusCode();
                using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                using var sr = new StreamReader(stream);
                scan.Begin();
                while (!scan.Done)
                {
                    string? line = await sr.ReadLineAsync(cts.Token);
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (RawEvents) Console.WriteLine("RAW " + line);
                    using var doc = JsonDocument.Parse(line);
                    if (!doc.RootElement.TryGetProperty("tagInventoryEvent", out var ev)) continue;
                    string epc = HexField(ev, "epcHex", "epc") ?? "?";
                    double rssi = ev.TryGetProperty("peakRssiCdbm", out var r) ? r.GetDouble() / 100.0 : 0;
                    long? readerUs = null;
                    if (doc.RootElement.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.String
                        && DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
                        readerUs = dto.ToUnixTimeMilliseconds() * 1000;
                    scan.Add(epc, rssi, readerUs);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                try { await Send(HttpMethod.Post, "profiles/stop"); } catch (RestException) { }
            }
        }

        /// Starter en midlertidig inventory med én antennekonfiguration, viser events i `seconds` sekunder og stopper igen.
        public async Task RunInventory(Dictionary<string, object> antennaConfig, double seconds,
                                       string? csvPath, string label, double power)
        {
            try { await Send(HttpMethod.Post, "profiles/stop"); } catch (RestException) { /* intet kørte */ }

            await Send(HttpMethod.Post, "profiles/inventory/start",
                new Dictionary<string, object> { ["antennaConfigs"] = new object[] { antennaConfig } });

            var stats = new Dictionary<string, (int count, double maxRssi, string tid)>();
            using var csv = CsvLog.Open(csvPath);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "data/stream");
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                resp.EnsureSuccessStatusCode();
                using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                using var sr = new StreamReader(stream);
                while (!cts.IsCancellationRequested)
                {
                    string? line = await sr.ReadLineAsync(cts.Token);
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    if (RawEvents) Console.WriteLine("RAW " + line);

                    using var doc = JsonDocument.Parse(line);
                    if (!doc.RootElement.TryGetProperty("tagInventoryEvent", out var ev)) continue;

                    // EPC/TID kan komme som hex (epcHex/tidHex) eller base64 (epc/tid) afhængigt af firmware
                    string epc = HexField(ev, "epcHex", "epc") ?? "?";
                    string tid = HexField(ev, "tidHex", "tid") ?? "";
                    double rssi = ev.TryGetProperty("peakRssiCdbm", out var r) ? r.GetDouble() / 100.0 : 0;
                    int ant = ev.TryGetProperty("antennaPort", out var a) ? a.GetInt32() : 1;

                    // Svar på skriveoperationer (password, Protected Mode) ender på "Response"
                    var responses = ev.EnumerateObject()
                        .Where(p => p.Name.EndsWith("Response"))
                        .Select(p => $"{p.Name}={p.Value.GetRawText()}");
                    string extra = string.Join("  ", responses);

                    Program_Count(stats, epc, rssi, tid);
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  EPC {epc}  TID {tid}  RSSI {rssi,6:F1} dBm  {extra}");
                    csv?.Row(label, power, epc, tid, rssi, ant, null);
                }
            }
            catch (OperationCanceledException) { /* tiden er gået */ }
            finally
            {
                try { await Send(HttpMethod.Post, "profiles/stop"); } catch (RestException) { }
            }

            Console.WriteLine("\nOpsummering:");
            if (stats.Count == 0) Console.WriteLine("  Ingen tags svarede.");
            foreach (var kv in stats.OrderByDescending(k => k.Value.count))
                Console.WriteLine($"  EPC {kv.Key}  læst {kv.Value.count,5}×  max RSSI {kv.Value.maxRssi,6:F1} dBm  TID {kv.Value.tid}");
            if (csvPath != null) Console.WriteLine($"\nLogget til {csvPath}");
        }

        public static bool RawEvents;   // --raw: vis hele JSON-eventet fra læseren

        static void Program_Count(Dictionary<string, (int count, double maxRssi, string tid)> stats, string epc, double rssi, string tid)
        {
            stats.TryGetValue(epc, out var st);
            stats[epc] = (st.count + 1, st.count == 0 ? rssi : Math.Max(st.maxRssi, rssi), tid);
        }

        /// Læser et felt som hex: først hex-feltet (fx epcHex), ellers base64-feltet (fx epc) omregnet til hex.
        static string? HexField(JsonElement ev, string hexName, string b64Name)
        {
            if (ev.TryGetProperty(hexName, out var h) && h.ValueKind == JsonValueKind.String && h.GetString() is { Length: > 0 } hs)
                return hs.ToUpperInvariant();
            if (ev.TryGetProperty(b64Name, out var b) && b.ValueKind == JsonValueKind.String && b.GetString() is { Length: > 0 } bs)
            {
                // Læseren bruger base64url ('-' og '_' i stedet for '+' og '/', ofte uden '='-padding)
                string std = bs.Replace('-', '+').Replace('_', '/');
                std = std.PadRight(std.Length + (4 - std.Length % 4) % 4, '=');
                try { return Convert.ToHexString(Convert.FromBase64String(std)); }
                catch (FormatException) { return bs; }
            }
            return null;
        }
    }
}
