using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using System.Diagnostics;
using System.Text.Json;

namespace PerformanceTestWeb.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PerformanceController : ControllerBase
{
    private readonly string _conn;
    public PerformanceController(IConfiguration cfg) =>
        _conn = cfg.GetConnectionString("Default")!;

    [HttpGet("status")]
    public IActionResult Status()
    {
        try
        {
            using var conn = new SqlConnection(_conn);
            conn.Open();
            var counts = new Dictionary<string, int>();
            foreach (var (key, tbl) in new[] {
                ("normalizovan", "dbo.Users"),
                ("denormalizovan", "dbo.UsersDenorm"),
                ("json", "dbo.UsersJson"),
                ("xml", "dbo.UsersXml") })
            {
                using var cmd = new SqlCommand($"SELECT COUNT(*) FROM {tbl}", conn);
                counts[key] = (int)cmd.ExecuteScalar()!;
            }
            return Ok(new { connected = true, counts });
        }
        catch (Exception ex)
        {
            return Ok(new { connected = false, error = ex.Message });
        }
    }

    [HttpPost("generate")]
    public IActionResult Generate([FromBody] GenerateRequest req)
    {
        int n = req.Rows switch { 1000 => 1_000, 10000 => 10_000, 100000 => 100_000, 1000000 => 1_000_000, _ => 1_000 };
        var podaci = GenerisiKorisnike(n);
        var rezultati = new Dictionary<string, long>();

        var sw = Stopwatch.StartNew();
        UbaciNormalizovano(podaci); rezultati["normalizovan"] = sw.ElapsedMilliseconds;
        sw.Restart();
        UbaciDenormalizovano(podaci); rezultati["denormalizovan"] = sw.ElapsedMilliseconds;
        sw.Restart();
        UbaciJson(podaci); rezultati["json"] = sw.ElapsedMilliseconds;
        sw.Restart();
        UbaciXml(podaci); rezultati["xml"] = sw.ElapsedMilliseconds;

        return Ok(new { rows = n, insertMs = rezultati });
    }

    [HttpPost("test")]
    public IActionResult Test()
    {
        var rezultati = new List<object>();

        rezultati.Add(MeriSelect("Normalizovan – ime",
            "SELECT u.Id,u.Name,a.Street,a.City,p.Phone FROM dbo.Users u " +
            "JOIN dbo.Addresses a ON a.UserId=u.Id JOIN dbo.Phones p ON p.UserId=u.Id " +
            "WHERE u.Name='Korisnik_0000001'", "select_ime"));
        rezultati.Add(MeriSelect("Denormalizovan – ime",
            "SELECT Id,Name,Street,City,Phone FROM dbo.UsersDenorm WHERE Name='Korisnik_0000001'", "select_ime"));
        rezultati.Add(MeriSelect("JSON – ime",
            "SELECT Id,JSON_VALUE(Data,'$.Name') AS Name FROM dbo.UsersJson " +
            "WHERE JSON_VALUE(Data,'$.Name')='Korisnik_0000001'", "select_ime"));
        rezultati.Add(MeriSelect("XML – ime",
            "SELECT Id,Data.value('(/User/Name)[1]','NVARCHAR(100)') AS Name FROM dbo.UsersXml " +
            "WHERE Data.value('(/User/Name)[1]','NVARCHAR(100)')='Korisnik_0000001'", "select_ime"));

        rezultati.Add(MeriSelect("Normalizovan – grad",
            "SELECT u.Id,u.Name,a.City FROM dbo.Users u JOIN dbo.Addresses a ON a.UserId=u.Id WHERE a.City='Beograd'", "select_grad"));
        rezultati.Add(MeriSelect("Denormalizovan – grad",
            "SELECT Id,Name,City FROM dbo.UsersDenorm WHERE City='Beograd'", "select_grad"));
        rezultati.Add(MeriSelect("JSON – grad",
            "SELECT Id,JSON_VALUE(Data,'$.Name') AS Name FROM dbo.UsersJson WHERE JSON_VALUE(Data,'$.City')='Beograd'", "select_grad"));
        rezultati.Add(MeriSelect("XML – grad",
            "SELECT Id,Data.value('(/User/Name)[1]','NVARCHAR(100)') AS Name FROM dbo.UsersXml " +
            "WHERE Data.value('(/User/City)[1]','NVARCHAR(100)')='Beograd'", "select_grad"));

        rezultati.Add(MeriUpdate("Normalizovan – update",
            "UPDATE dbo.Addresses SET City='Beograd' WHERE City='Zemun'", "update"));
        rezultati.Add(MeriUpdate("Denormalizovan – update",
            "UPDATE dbo.UsersDenorm SET City='Beograd' WHERE City='Zemun'", "update"));
        rezultati.Add(MeriUpdate("JSON – update",
            "UPDATE dbo.UsersJson SET Data=JSON_MODIFY(Data,'$.City','Beograd') WHERE JSON_VALUE(Data,'$.City')='Zemun'", "update"));
        rezultati.Add(MeriUpdate("XML – update",
            "UPDATE dbo.UsersXml SET Data.modify('replace value of (/User/City/text())[1] with \"Beograd\"') " +
            "WHERE Data.value('(/User/City)[1]','NVARCHAR(100)')='Zemun'", "update"));

        return Ok(rezultati);
    }

    [HttpDelete("clear")]
    public IActionResult Clear()
    {
        using var conn = new SqlConnection(_conn);
        conn.Open();
        int total = 0;
        foreach (var tbl in new[] { "dbo.Phones", "dbo.Addresses", "dbo.Users", "dbo.UsersDenorm", "dbo.UsersJson", "dbo.UsersXml" })
        {
            using var cmd = new SqlCommand($"DELETE FROM {tbl}", conn);
            cmd.CommandTimeout = 300;
            total += cmd.ExecuteNonQuery();
        }
        return Ok(new { deletedRows = total });
    }

    private object MeriSelect(string naziv, string sql, string grupa)
    {
        using var conn = new SqlConnection(_conn);
        conn.Open();
        using (var cmd = new SqlCommand(sql, conn)) using (var r = cmd.ExecuteReader()) while (r.Read()) { }
        long ukupno = 0; int redova = 0;
        for (int i = 0; i < 3; i++)
        {
            var sw = Stopwatch.StartNew();
            using var cmd = new SqlCommand(sql, conn);
            using var reader = cmd.ExecuteReader();
            redova = 0;
            while (reader.Read()) redova++;
            sw.Stop();
            ukupno += sw.ElapsedMilliseconds;
        }
        return new { naziv, vremeMs = ukupno / 3, redova, tip = "select", grupa };
    }

    private object MeriUpdate(string naziv, string sql, string grupa)
    {
        using var conn = new SqlConnection(_conn);
        conn.Open();
        var sw = Stopwatch.StartNew();
        using var cmd = new SqlCommand(sql, conn);
        cmd.CommandTimeout = 300;
        int affected = cmd.ExecuteNonQuery();
        sw.Stop();
        return new { naziv, vremeMs = sw.ElapsedMilliseconds, redova = affected, tip = "update", grupa };
    }

    private List<(string Name, string Street, string City, string Phone)> GenerisiKorisnike(int n)
    {
        var gradovi = new[] { "Beograd", "Novi Sad", "Nis", "Kragujevac", "Subotica", "Zemun", "Pancevo", "Zrenjanin" };
        var ulice = new[] { "Knez Mihailova", "Bulevar Kralja Aleksandra", "Cara Dusana", "Nemanjina", "Terazije" };
        var rnd = new Random(42);
        var lista = new List<(string, string, string, string)>(n);
        for (int i = 1; i <= n; i++)
            lista.Add(($"Korisnik_{i:D7}", $"{ulice[rnd.Next(ulice.Length)]} {rnd.Next(1, 200)}",
                gradovi[rnd.Next(gradovi.Length)], $"06{rnd.Next(10000000, 99999999)}"));
        return lista;
    }

    private void UbaciNormalizovano(List<(string Name, string Street, string City, string Phone)> podaci)
    {
        using var conn = new SqlConnection(_conn);
        conn.Open();
        foreach (var p in podaci)
        {
            using var cmdU = new SqlCommand("INSERT INTO dbo.Users(Name) VALUES(@N);SELECT SCOPE_IDENTITY();", conn);
            cmdU.Parameters.AddWithValue("@N", p.Name);
            int uid = Convert.ToInt32(cmdU.ExecuteScalar());
            using var cmdA = new SqlCommand("INSERT INTO dbo.Addresses(UserId,Street,City) VALUES(@U,@S,@C)", conn);
            cmdA.Parameters.AddWithValue("@U", uid); cmdA.Parameters.AddWithValue("@S", p.Street); cmdA.Parameters.AddWithValue("@C", p.City);
            cmdA.ExecuteNonQuery();
            using var cmdP = new SqlCommand("INSERT INTO dbo.Phones(UserId,Phone) VALUES(@U,@P)", conn);
            cmdP.Parameters.AddWithValue("@U", uid); cmdP.Parameters.AddWithValue("@P", p.Phone);
            cmdP.ExecuteNonQuery();
        }
    }

    private void UbaciDenormalizovano(List<(string Name, string Street, string City, string Phone)> podaci)
    {
        using var conn = new SqlConnection(_conn);
        conn.Open();
        foreach (var p in podaci)
        {
            using var cmd = new SqlCommand("INSERT INTO dbo.UsersDenorm(Name,Street,City,Phone) VALUES(@N,@S,@C,@P)", conn);
            cmd.Parameters.AddWithValue("@N", p.Name); cmd.Parameters.AddWithValue("@S", p.Street);
            cmd.Parameters.AddWithValue("@C", p.City); cmd.Parameters.AddWithValue("@P", p.Phone);
            cmd.ExecuteNonQuery();
        }
    }

    private void UbaciJson(List<(string Name, string Street, string City, string Phone)> podaci)
    {
        using var conn = new SqlConnection(_conn);
        conn.Open();
        foreach (var p in podaci)
        {
            var json = JsonSerializer.Serialize(new { p.Name, p.Street, p.City, p.Phone });
            using var cmd = new SqlCommand("INSERT INTO dbo.UsersJson(Data) VALUES(@D)", conn);
            cmd.Parameters.AddWithValue("@D", json);
            cmd.ExecuteNonQuery();
        }
    }

    private void UbaciXml(List<(string Name, string Street, string City, string Phone)> podaci)
    {
        using var conn = new SqlConnection(_conn);
        conn.Open();
        foreach (var p in podaci)
        {
            var xml = $"<User><Name>{Esc(p.Name)}</Name><Street>{Esc(p.Street)}</Street><City>{Esc(p.City)}</City><Phone>{Esc(p.Phone)}</Phone></User>";
            using var cmd = new SqlCommand("INSERT INTO dbo.UsersXml(Data) VALUES(@D)", conn);
            cmd.Parameters.AddWithValue("@D", xml);
            cmd.ExecuteNonQuery();
        }
    }

    private static string Esc(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
}

public record GenerateRequest(int Rows);
