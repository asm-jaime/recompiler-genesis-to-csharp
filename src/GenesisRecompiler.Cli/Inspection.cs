using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Cli;

public sealed class Inspection
{
    private readonly RoutineMap program;
    private readonly DataMap data;
    private readonly DataWriter writer;
    private readonly string sha1;
    private readonly JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public Inspection(byte[] rom)
    {
        var compilation = new GenesisPipeline().Compile(rom);
        program = compilation.Program;
        data = compilation.Analysis;
        writer = new DataWriter(data);
        sha1 = Convert.ToHexStringLower(SHA1.HashData(rom));
    }

    public string Analyze()
    {
        return JsonSerializer.Serialize(new
        {
            sha1,
            routines = program.Routines.Count,
            unresolvedJumps = program.UnresolvedJumps.Count,
            groups = data.Groups.Select(group => new
            {
                view = writer.ViewName(group),
                group.Stride,
                group.ReadOnly,
                fields = group.Fields.Select(field => new
                {
                    address = Address(group, field).ToString("X6"),
                    field.Offset,
                    field.Size,
                    field.ElementCount
                })
            })
        }, options);
    }

    public string Readers(uint address) => Sites(address, access => access.Read);

    public string Writers(uint address) => Sites(address, access => access.Written);

    private uint Address(DataGroup group, DataField field)
    {
        return (group.Address + (uint)field.Offset) & RomImage.AddressMask;
    }

    private string Sites(uint address, Func<DataAccess, bool> include)
    {
        var matches = from layout in data.Groups
                      from field in layout.Fields
                      where Address(layout, field) == address
                      from access in field.Accesses
                      where include(access)
                      orderby access.Entry, access.Site
                      select new
                      {
                          view = writer.ViewName(layout),
                          layout.Stride,
                          field.Offset,
                          field.Size,
                          field.ElementCount,
                          method = writer.Method(access.Entry),
                          entry = access.Entry.ToString("X6"),
                          site = access.Site.ToString("X6"),
                          access.Read,
                          access.Written
                      };
        return JsonSerializer.Serialize(matches, options);
    }

    public string Routine(uint entry)
    {
        var routine = program.Routines.FirstOrDefault(candidate => candidate.Entry == entry)
            ?? throw new ArgumentException($"No discovered routine starts at {entry:X6}");
        return JsonSerializer.Serialize(new
        {
            method = writer.Method(entry),
            routine.Source,
            calls = routine.Calls.Select(address => address.ToString("X6")),
            routine.Instructions
        }, options);
    }
}
