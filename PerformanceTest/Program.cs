using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace PerformanceTest
{
    class Program
    {
        const string ConnectionString =
            "Server=localhost;Database=PerformanceTest;Trusted_Connection=True;TrustServerCertificate=True;";

        static void Main(string[] args)
        {
            Console.WriteLine("=== PERFORMANCE TEST - Baza podataka ===\n");
            Console.WriteLine("Izaberi opciju:");
            Console.WriteLine("1 - Generisi podatke (1k / 10k / 1M)");
            Console.WriteLine("2 - Pokreni testove performansi");
            Console.WriteLine("3 - Obrisi sve podatke");
            Console.Write("\nIzbor: ");

            var izbor = Console.ReadLine();
            switch (izbor)
            {
                case "1": GenerisiPodatke(); break;
                case "2": PokreniTestove(); break;
                case "3": ObrisiPodatke(); break;
                default: Console.WriteLine("Nepoznata opcija."); break;
            }

            Console.WriteLine("\nPritisni Enter za izlaz...");
            Console.ReadLine();
        }

        // ============================================================
        // GENERISANJE PODATAKA
        // ============================================================

        static void GenerisiPodatke()
        {
            Console.WriteLine("\nKoliko redova da generises?");
            Console.WriteLine("1 - 1.000 redova");
            Console.WriteLine("2 - 10.000 redova");
            Console.WriteLine("3 - 100.000 redova");
            Console.WriteLine("4 - 1.000.000 redova");
            Console.Write("Izbor: ");

            int brojRedova = Console.ReadLine() switch
            {
                "1" => 1_000,
                "2" => 10_000,
                "3" => 100_000,
                "4" => 1_000_000,
                _ => 1_000
            };

            Console.WriteLine($"\nGenerisem {brojRedova:N0} redova...\n");
            var podaci = GenerisiListuKorisnika(brojRedova);

            var sw = Stopwatch.StartNew();
            Console.Write("1. Normalizovan model...  ");
            UbaciNormalizovano(podaci);
            Console.WriteLine($"✓ ({sw.ElapsedMilliseconds} ms)");

            sw.Restart();
            Console.Write("2. Denormalizovan model...");
            UbaciDenormalizovano(podaci);
            Console.WriteLine($"✓ ({sw.ElapsedMilliseconds} ms)");

            sw.Restart();
            Console.Write("3. JSON model...          ");
            UbaciJson(podaci);
            Console.WriteLine($"✓ ({sw.ElapsedMilliseconds} ms)");

            sw.Restart();
            Console.Write("4. XML model...           ");
            UbaciXml(podaci);
            Console.WriteLine($"✓ ({sw.ElapsedMilliseconds} ms)");

            Console.WriteLine($"\n✅ Generisanje zavrseno! {brojRedova:N0} redova u svakom modelu.");
        }

        static List<(string Name, string Street, string City, string Phone)> GenerisiListuKorisnika(int broj)
        {
            var gradovi = new[] { "Beograd", "Novi Sad", "Nis", "Kragujevac", "Subotica", "Zemun", "Pancevo", "Zrenjanin" };
            var ulice = new[] { "Knez Mihailova", "Bulevar Kralja Aleksandra", "Cara Dusana", "Nemanjina", "Terazije" };
            var random = new Random(42);
            var lista = new List<(string, string, string, string)>(broj);

            for (int i = 1; i <= broj; i++)
            {
                lista.Add((
                    Name: $"Korisnik_{i:D7}",
                    Street: $"{ulice[random.Next(ulice.Length)]} {random.Next(1, 200)}",
                    City: gradovi[random.Next(gradovi.Length)],
                    Phone: $"06{random.Next(10000000, 99999999)}"
                ));
            }
            return lista;
        }

        // ── INSERT: Normalizovan ──────────────────────────────────────
        static void UbaciNormalizovano(List<(string Name, string Street, string City, string Phone)> podaci)
        {
            using var conn = new SqlConnection(ConnectionString);
            conn.Open();

            foreach (var p in podaci)
            {
                using var cmdUser = new SqlCommand(
                    "INSERT INTO dbo.Users (Name) VALUES (@Name); SELECT SCOPE_IDENTITY();", conn);
                cmdUser.Parameters.AddWithValue("@Name", p.Name);
                int userId = Convert.ToInt32(cmdUser.ExecuteScalar());

                using var cmdAddr = new SqlCommand(
                    "INSERT INTO dbo.Addresses (UserId, Street, City) VALUES (@UserId, @Street, @City)", conn);
                cmdAddr.Parameters.AddWithValue("@UserId", userId);
                cmdAddr.Parameters.AddWithValue("@Street", p.Street);
                cmdAddr.Parameters.AddWithValue("@City", p.City);
                cmdAddr.ExecuteNonQuery();

                using var cmdPhone = new SqlCommand(
                    "INSERT INTO dbo.Phones (UserId, Phone) VALUES (@UserId, @Phone)", conn);
                cmdPhone.Parameters.AddWithValue("@UserId", userId);
                cmdPhone.Parameters.AddWithValue("@Phone", p.Phone);
                cmdPhone.ExecuteNonQuery();
            }
        }

        // ── INSERT: Denormalizovan ────────────────────────────────────
        static void UbaciDenormalizovano(List<(string Name, string Street, string City, string Phone)> podaci)
        {
            using var conn = new SqlConnection(ConnectionString);
            conn.Open();

            foreach (var p in podaci)
            {
                using var cmd = new SqlCommand(
                    "INSERT INTO dbo.UsersDenorm (Name, Street, City, Phone) VALUES (@Name, @Street, @City, @Phone)", conn);
                cmd.Parameters.AddWithValue("@Name", p.Name);
                cmd.Parameters.AddWithValue("@Street", p.Street);
                cmd.Parameters.AddWithValue("@City", p.City);
                cmd.Parameters.AddWithValue("@Phone", p.Phone);
                cmd.ExecuteNonQuery();
            }
        }

        // ── INSERT: JSON ──────────────────────────────────────────────
        static void UbaciJson(List<(string Name, string Street, string City, string Phone)> podaci)
        {
            using var conn = new SqlConnection(ConnectionString);
            conn.Open();

            foreach (var p in podaci)
            {
                var json = JsonSerializer.Serialize(new { p.Name, p.Street, p.City, p.Phone });
                using var cmd = new SqlCommand(
                    "INSERT INTO dbo.UsersJson (Data) VALUES (@Data)", conn);
                cmd.Parameters.AddWithValue("@Data", json);
                cmd.ExecuteNonQuery();
            }
        }

        // ── INSERT: XML ───────────────────────────────────────────────
        static void UbaciXml(List<(string Name, string Street, string City, string Phone)> podaci)
        {
            using var conn = new SqlConnection(ConnectionString);
            conn.Open();

            foreach (var p in podaci)
            {
                var xml = $"<User><Name>{EscapeXml(p.Name)}</Name>" +
                          $"<Street>{EscapeXml(p.Street)}</Street>" +
                          $"<City>{EscapeXml(p.City)}</City>" +
                          $"<Phone>{EscapeXml(p.Phone)}</Phone></User>";
                using var cmd = new SqlCommand(
                    "INSERT INTO dbo.UsersXml (Data) VALUES (@Data)", conn);
                cmd.Parameters.AddWithValue("@Data", xml);
                cmd.ExecuteNonQuery();
            }
        }

        static string EscapeXml(string s) =>
            s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
             .Replace("\"", "&quot;").Replace("'", "&apos;");

        // ============================================================
        // TESTOVI PERFORMANSI
        // ============================================================

        static void PokreniTestove()
        {
            Console.WriteLine("\n=== TESTOVI PERFORMANSI ===\n");
            var rezultati = new List<Rezultat>();

            Console.WriteLine("--- SELECT po imenu ---");
            rezultati.Add(MeriSelect("Normalizovan",
                "SELECT u.Id, u.Name, a.Street, a.City, p.Phone " +
                "FROM dbo.Users u " +
                "JOIN dbo.Addresses a ON a.UserId = u.Id " +
                "JOIN dbo.Phones p ON p.UserId = u.Id " +
                "WHERE u.Name = 'Korisnik_0000001'"));

            rezultati.Add(MeriSelect("Denormalizovan",
                "SELECT Id, Name, Street, City, Phone FROM dbo.UsersDenorm " +
                "WHERE Name = 'Korisnik_0000001'"));

            rezultati.Add(MeriSelect("JSON",
                "SELECT Id, JSON_VALUE(Data,'$.Name') AS Name, " +
                "JSON_VALUE(Data,'$.Street') AS Street, " +
                "JSON_VALUE(Data,'$.City') AS City " +
                "FROM dbo.UsersJson " +
                "WHERE JSON_VALUE(Data,'$.Name') = 'Korisnik_0000001'"));

            rezultati.Add(MeriSelect("XML",
                "SELECT Id, Data.value('(/User/Name)[1]','NVARCHAR(100)') AS Name " +
                "FROM dbo.UsersXml " +
                "WHERE Data.value('(/User/Name)[1]','NVARCHAR(100)') = 'Korisnik_0000001'"));

            Console.WriteLine("\n--- SELECT po gradu ---");
            rezultati.Add(MeriSelect("Normalizovan - grad",
                "SELECT u.Id, u.Name, a.City FROM dbo.Users u " +
                "JOIN dbo.Addresses a ON a.UserId = u.Id " +
                "WHERE a.City = 'Beograd'"));

            rezultati.Add(MeriSelect("Denormalizovan - grad",
                "SELECT Id, Name, City FROM dbo.UsersDenorm WHERE City = 'Beograd'"));

            rezultati.Add(MeriSelect("JSON - grad",
                "SELECT Id, JSON_VALUE(Data,'$.Name') AS Name " +
                "FROM dbo.UsersJson " +
                "WHERE JSON_VALUE(Data,'$.City') = 'Beograd'"));

            rezultati.Add(MeriSelect("XML - grad",
                "SELECT Id, Data.value('(/User/Name)[1]','NVARCHAR(100)') AS Name " +
                "FROM dbo.UsersXml " +
                "WHERE Data.value('(/User/City)[1]','NVARCHAR(100)') = 'Beograd'"));

            Console.WriteLine("\n--- UPDATE (promena grada) ---");
            rezultati.Add(MeriUpdate("Normalizovan",
                "UPDATE dbo.Addresses SET City = 'Beograd' WHERE City = 'Zemun'"));

            rezultati.Add(MeriUpdate("Denormalizovan",
                "UPDATE dbo.UsersDenorm SET City = 'Beograd' WHERE City = 'Zemun'"));

            rezultati.Add(MeriUpdate("JSON",
                "UPDATE dbo.UsersJson " +
                "SET Data = JSON_MODIFY(Data, '$.City', 'Beograd') " +
                "WHERE JSON_VALUE(Data, '$.City') = 'Zemun'"));

            rezultati.Add(MeriUpdate("XML",
                "UPDATE dbo.UsersXml " +
                "SET Data.modify('replace value of (/User/City/text())[1] with \"Beograd\"') " +
                "WHERE Data.value('(/User/City)[1]','NVARCHAR(100)') = 'Zemun'"));

            Console.WriteLine("\n\n========================================");
            Console.WriteLine("         REZULTATI MERENJA               ");
            Console.WriteLine("========================================");
            Console.WriteLine($"{"Test",-30} {"Vreme (ms)",12} {"Redova",10}");
            Console.WriteLine(new string('-', 55));
            foreach (var r in rezultati)
                Console.WriteLine($"{r.Naziv,-30} {r.VremeMs,12:N0} {r.BrojRedova,10:N0}");

            SacuvajCsv(rezultati);
        }

        static Rezultat MeriSelect(string naziv, string sql)
        {
            using var conn = new SqlConnection(ConnectionString);
            conn.Open();

            using (var cmd = new SqlCommand(sql, conn))
            using (var reader = cmd.ExecuteReader())
                while (reader.Read()) { }

            long ukupno = 0;
            int brojRedova = 0;

            for (int i = 0; i < 3; i++)
            {
                var sw = Stopwatch.StartNew();
                using var cmd = new SqlCommand(sql, conn);
                using var reader = cmd.ExecuteReader();
                brojRedova = 0;
                while (reader.Read()) brojRedova++;
                sw.Stop();
                ukupno += sw.ElapsedMilliseconds;
            }

            long prosek = ukupno / 3;
            Console.WriteLine($"  {naziv,-28} {prosek,6} ms  ({brojRedova:N0} redova)");
            return new Rezultat(naziv, prosek, brojRedova);
        }

        static Rezultat MeriUpdate(string naziv, string sql)
        {
            using var conn = new SqlConnection(ConnectionString);
            conn.Open();

            var sw = Stopwatch.StartNew();
            using var cmd = new SqlCommand(sql, conn);
            cmd.CommandTimeout = 300;
            int affected = cmd.ExecuteNonQuery();
            sw.Stop();

            Console.WriteLine($"  {naziv,-28} {sw.ElapsedMilliseconds,6} ms  ({affected:N0} redova azurirano)");
            return new Rezultat(naziv, sw.ElapsedMilliseconds, affected);
        }

        static void SacuvajCsv(List<Rezultat> rezultati)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Naziv,VremeMs,BrojRedova");
            foreach (var r in rezultati)
                sb.AppendLine($"{r.Naziv},{r.VremeMs},{r.BrojRedova}");

            string putanja = $"rezultati_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            System.IO.File.WriteAllText(putanja, sb.ToString());
            Console.WriteLine($"\n📊 Rezultati sacuvani u: {putanja}");
        }

        // ============================================================
        // BRISANJE PODATAKA
        // ============================================================

        static void ObrisiPodatke()
        {
            Console.Write("\nSigurno zelite da obrisete SVE podatke? (da/ne): ");
            if (Console.ReadLine()?.Trim().ToLower() != "da") return;

            using var conn = new SqlConnection(ConnectionString);
            conn.Open();

            string[] tabele = { "dbo.Phones", "dbo.Addresses", "dbo.Users",
                                 "dbo.UsersDenorm", "dbo.UsersJson", "dbo.UsersXml" };

            foreach (var t in tabele)
            {
                using var cmd = new SqlCommand($"DELETE FROM {t}", conn);
                cmd.CommandTimeout = 300; cmd.ExecuteNonQuery();
                int n = cmd.ExecuteNonQuery();
                Console.WriteLine($"  {t,-25} {n:N0} redova obrisano");
            }

            Console.WriteLine("✅ Podaci obrisani.");
        }

        record Rezultat(string Naziv, long VremeMs, int BrojRedova);
    }
}