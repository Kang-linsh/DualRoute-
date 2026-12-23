using System;
using System.Linq;
using System.Collections.Generic;

class Fake : Native
{
    public int fail = 2;
    public List<string> added = new List<string>();
    public override void Add(Row r)
    {
        if (added.Count == fail)
            throw new Exception("test");
        added.Add(r.Key());
    }

    public override void Update(Row r, bool del)
    {
        if (del)
            added.Remove(r.Key());
    }
}

class Tests
{
    static void Assert(bool ok)
    {
        if (!ok)
            throw new Exception("failed");
    }

    [STAThread]
    static void Main()
    {
        var a = new Link
        {
            index = 101,
            gw = "192.0.2.1"
        };
        var b = new Link
        {
            index = 102,
            gw = "198.51.100.1"
        };
        var h = Session.Host("http://192.0.2.10:8081/example?q=1");
        Assert(h == "192.0.2.10");
        Assert(Session.Host("https://Example.org/path") == "example.org");
        var p = Session.Plan(a, b, Session.Resolve(new[] { h, h }), new List<Row>());
        Assert(p.Count == 3 && p[0].idx == 101 && p[1].idx == 102 && p[2].Key() == "128.0.0.0/1");
        var f = new Fake();
        var s = new Session
        {
            api = f
        };
        try
        {
            s.Start(p);
        }
        catch
        {
        }

        Assert(f.added.Count == 0);
        f.fail = 9;
        s.Start(p);
        Assert(f.added.Count == 3);
        s.Stop();
        Assert(f.added.Count == 0);
        Console.WriteLine("simulation OK");
        Assert(Session.Plan(b, a, new[] { h }, new List<Row>())[0].idx == 102);
        foreach (var bad in new[]
        {
            p[0],
            p[1]
        }

        )
        {
            bool refused = false;
            try
            {
                Session.Plan(a, b, new[] { h }, new List<Row> { bad });
            }
            catch
            {
                refused = true;
            }

            Assert(refused);
        }

        Assert(p[0].valid == 120 && p[0].preferred == 120 && p[0].immortal == 0);
        Assert(p[1].Key() == "0.0.0.0/1");
        foreach (string invalid in new[]
        {
            "ftp://example.org",
            "https://user@example.org",
            "http://[::1]"
        }

        )
        {
            bool rejected = false;
            try
            {
                Session.Host(invalid);
            }
            catch
            {
                rejected = true;
            }

            Assert(rejected);
        }

        Console.WriteLine("All offline checks passed.");
    }
}
