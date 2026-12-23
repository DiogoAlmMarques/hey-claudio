using System;
using System.Collections.Generic;
using System.IO;

// Other chats Claude can move the call to, with: HeyClaudio.exe --call <name or chat ID>
// topics.txt has one line per chat: Name|chat ID
static partial class HeyClaudio
{
    class Topic { public string Name, Id; }

    static Topic FindTopic(string name)
    {
        Guid direct;
        if (Guid.TryParse(name, out direct)) return new Topic { Name = "chat " + name, Id = direct.ToString() };
        string path = Path.Combine(Dir, "topics.txt");
        if (!File.Exists(path)) return null;
        foreach (string line in File.ReadAllLines(path))
        {
            string[] p = line.Split('|');
            Guid g;
            if (p.Length >= 2 && Guid.TryParse(p[1].Trim(), out g) && p[0].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                return new Topic { Name = p[0].Trim(), Id = p[1].Trim() };
        }
        return null;
    }
}