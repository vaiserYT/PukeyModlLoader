using System.Security.Cryptography;
using System.Text;

namespace Reflux;

// Directory indexes for this game's unsigned, unencrypted Windows containers.
// No asset payloads are read.
static class Assets
{
    // This is a package-derived object path. Blueprints can export additional objects.
    public static IEnumerable<string> ObjectPaths(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            if (!file.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase)) continue;
            string name = file[..^7].Replace('\\','/').TrimStart('/');
            string project = Program.Project + "/Content/";
            string package;
            if (name.StartsWith(project, StringComparison.OrdinalIgnoreCase)) package = "/Game/" + name[project.Length..];
            else if (name.StartsWith("Engine/Content/", StringComparison.OrdinalIgnoreCase)) package = "/Engine/" + name[15..];
            else continue;
            if (package.Contains("..") || package.EndsWith('/')) throw new InvalidDataException($"Invalid package path {file}");
            yield return package + "." + Path.GetFileName(package);
        }
    }

    static int Count(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        return count is >= 0 and <= 1_000_000 ? count : throw new InvalidDataException("Invalid index size.");
    }

    static string Str(BinaryReader reader)
    {
        int n = reader.ReadInt32();
        if (n is < -65536 or > 65536) throw new InvalidDataException("Invalid string length.");
        var encoding = n < 0 ? Encoding.Unicode : Encoding.UTF8;
        return encoding.GetString(reader.ReadBytes(n < 0 ? -2 * n : n)).TrimEnd('\0');
    }

    public static List<string> Io(string path)
    {
        using var file = File.OpenRead(path);
        using var r = new BinaryReader(file);
        if (!r.ReadBytes(16).AsSpan().SequenceEqual("-==--==--==--==-"u8) || r.ReadByte() != 8)
            throw new InvalidDataException("Expected UTOC v8.");
        int Field(int offset) { file.Position = offset; return r.ReadInt32(); }
        if ((Field(80) & 14) != 8) throw new InvalidDataException("An unsigned, unencrypted IoStore index is required.");
        long index = checked(Field(20) + 22L * Field(24) + 4L * Field(84) + 4L * Field(96) +
            (long)Field(28) * Field(32) + (long)Field(36) * Field(40));
        file.Position = index;
        string mount = Str(r).Replace('\\','/');
        string prefix = mount.StartsWith("../../../", StringComparison.Ordinal) ? mount[9..] : mount;
        prefix = prefix.Trim('/');
        if (prefix.Length > 0) prefix += "/";
        var dirs = new (int name, int child, int sibling, int first)[Count(r)];
        for (int i = 0; i < dirs.Length; i++)
            dirs[i] = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        var files = new (int name, int next, int chunk)[Count(r)];
        for (int i = 0; i < files.Length; i++)
            files[i] = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        string[] strings = new string[Count(r)];
        for (int i = 0; i < strings.Length; i++) strings[i] = Str(r);
        var paths = new List<string>();
        var stack = new Stack<(int,string)>();
        stack.Push((0, prefix));
        int remaining = dirs.Length;
        while (stack.TryPop(out var item))
        {
            if (--remaining < 0) throw new InvalidDataException("Directory cycle.");
            var (id, parent) = item;
            var d = dirs[id];
            string current = id == 0 ? parent : parent + strings[d.name] + "/";
            if (current.Length > 4096) throw new InvalidDataException("Invalid IoStore path.");
            if (d.sibling != -1) stack.Push((d.sibling, parent));
            if (d.child != -1) stack.Push((d.child, current));
            for (int i = d.first; i != -1; i = files[i].next)
            {
                if (paths.Count >= files.Length) throw new InvalidDataException("File cycle.");
                paths.Add(current + strings[files[i].name]);
            }
        }
        return paths;
    }

    public static List<string> Pak(string path)
    {
        using var file = File.OpenRead(path);
        using var r = new BinaryReader(file);
        file.Seek(-204, SeekOrigin.End);
        if (r.ReadUInt32() != 0x5a6f12e1 || r.ReadInt32() != 12)
            throw new InvalidDataException("Expected PAK v12.");
        file.Position = r.ReadInt64();
        _ = Str(r);
        int count = Count(r);
        _ = r.ReadUInt64();
        if (r.ReadInt32() != 0) file.Position += 36;
        if (r.ReadInt32() == 0) throw new InvalidDataException("Missing PAK directory.");
        file.Position = r.ReadInt64();
        int dirs = Count(r);
        var paths = new List<string>(count);
        for (int i = 0; i < dirs; i++)
        {
            var dir = Str(r);
            int files = Count(r);
            for (int j = 0; j < files; j++)
            {
                paths.Add(dir + Str(r));
                _ = r.ReadInt32();
            }
        }
        return paths;
    }
}

// Small legacy v8B PAKs for loose files, not cooked IoStore packages.
static class Pack
{
    record Entry(string Name, long Offset, long Length, byte[] Digest);

    static void Header(BinaryWriter w, Entry entry, bool local)
    {
        w.Write(local ? 0L : entry.Offset);
        w.Write(entry.Length);
        w.Write(entry.Length);
        w.Write(0);
        w.Write(entry.Digest);
        w.Write((byte)0);
        w.Write(0);
    }

    static void Str(BinaryWriter w, string s)
    {
        bool wide = s.Any(c => c > 127);
        w.Write((s.Length + 1) * (wide ? -1 : 1));
        w.Write((wide ? Encoding.Unicode : Encoding.ASCII).GetBytes(s + "\0"));
    }

    public static void Create(string folder, string output)
    {
        if (!output.EndsWith("_P.pak", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a new filename ending in _P.pak.");
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
        var files = Directory.GetFiles(folder, "*", options).Order(StringComparer.Ordinal).ToArray();
        if (files.Length == 0) throw new InvalidDataException("No files found.");
        var entries = new List<Entry>();
        string temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var w = new BinaryWriter(File.Open(temp, FileMode.CreateNew, FileAccess.Write)))
            {
                foreach (var path in files)
                {
                    string name = Path.GetRelativePath(folder, path).Replace('\\','/');
                    if (!name.StartsWith(Program.Project + "/", StringComparison.Ordinal) ||
                        Path.GetExtension(name).ToLowerInvariant() is ".uasset" or ".ubulk" or ".uexp" or ".umap" or ".pak" or ".utoc" or ".ucas")
                        throw new InvalidDataException($"Expected a loose file inside {Program.Project}/: {name}");
                    using var src = File.OpenRead(path);
                    var e = new Entry(name, w.BaseStream.Position, src.Length, SHA1.HashData(src));
                    entries.Add(e);
                    Header(w, e, true);
                    src.Position = 0;
                    src.CopyTo(w.BaseStream);
                }
                long offset = w.BaseStream.Position;
                using var buffer = new MemoryStream();
                using var index = new BinaryWriter(buffer);
                Str(index, "../../../");
                index.Write(entries.Count);
                foreach (var e in entries) { Str(index, e.Name); Header(index, e, false); }
                var bytes = buffer.ToArray();
                w.Write(bytes);
                w.Write(new byte[17]);
                w.Write(0x5a6f12e1);
                w.Write(8);
                w.Write(offset);
                w.Write(buffer.Length);
                w.Write(SHA1.HashData(bytes));
                w.Write(new byte[160]);
            }
            File.Move(temp, output);
        }
        finally { File.Delete(temp); }
    }
}
