using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

public sealed class PersistenceAndDrivers : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("sdc-tests-");
    private string FilePath(string name) => Path.Combine(_folder.FullName, name);

    public void Dispose()
    {
        if (_folder.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),StringComparison.OrdinalIgnoreCase)==true &&
            _folder.Name.StartsWith("sdc-tests-",StringComparison.Ordinal)) _folder.Delete(true);
    }

    [Fact]
    public void ProfilesPersistAndSnapshotsAreIndependent()
    {
        var state=new AppSettings {Zero=new Calibration(RightX:.014f,GyroY:1.5f)};
        state.Profiles[0].Buttons[DeckButton.X]=ActionId.KeyX;
        state.Profiles[1].Games.Add("runner.exe");
        state.SelectedId=state.Profiles[2].Id;
        state.Profiles[1].Output=OutputKind.DualSense;
        state.Validate();
        var json=FilePath("settings.json");
        SettingsFile.Save(json,state);
        var restored=SettingsFile.Read<AppSettings>(json,s=>s.Validate());
        Assert.Equal(state.SelectedId,restored.SelectedId);
        Assert.Equal(OutputKind.KeyboardMouse,restored.Selected.Output);
        Assert.Equal(OutputKind.DualSense,restored.ForGame("RUNNER.EXE").Output);
        Assert.Equal(restored.Selected,restored.ForGame("other.exe"));
        Assert.Equal(state.Zero,restored.Zero);
        var copy=SettingsFile.Clone(restored);
        copy.LinkGames=false;
        copy.Profiles[0].Buttons[DeckButton.X]=ActionId.None;
        Assert.Equal(ActionId.KeyX,restored.Profiles[0].Buttons[DeckButton.X]);
        Assert.Equal(copy.Selected,copy.ForGame("runner.exe"));
        SettingsFile.Save(json,copy);
        Assert.False(SettingsFile.Read<AppSettings>(json,s=>s.Validate()).LinkGames);
        Assert.Single(Directory.GetFiles(_folder.FullName));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Profiles\":[]}")]
    [InlineData("{\"Profiles\":[null]}")]
    [InlineData("{\"Profiles\":[{\"Output\":43}]}")]
    [InlineData("{\"Profiles\":[{\"Output\":\"Nonexistent\"}]}")]
    [InlineData("{\"Profiles\":[{\"Buttons\":null}]}")]
    [InlineData("{\"Profiles\":[{\"Games\":[\"../app.exe\"]}]}")]
    [InlineData("{\"Profiles\":[{\"Name\":\"\"}]}")]
    public void UnreadableSettingsArePreserved(string invalid)
    {
        string file=FilePath("test.json");
        File.WriteAllText(file,invalid);
        var messages=new List<string>();
        var settings=SettingsFile.Load<AppSettings>(file,s=>s.Validate(),messages.Add);
        Assert.NotEmpty(settings.Profiles);
        Assert.Single(messages);
        Assert.Equal(invalid,File.ReadAllText(Assert.Single(Directory.GetFiles(_folder.FullName,"*.invalid"))));
    }

    [Fact]
    public void SettingsApplyLimits()
    {
        var p=new Profile { Rumble=255 };
        p.LeftStick.Deadzone=90; p.LeftStick.Outer=1; p.LeftTrigger.End=40; p.Motion.Smoothing=99;
        p.RightPad.Sensitivity=-800;
        p.Validate();
        Assert.Equal(45,p.LeftStick.Deadzone);
        Assert.Equal(50,p.LeftStick.Outer);
        Assert.Equal(50,p.LeftTrigger.End);
        Assert.Equal(95,p.Motion.Smoothing);
        Assert.Equal(10,p.RightPad.Sensitivity);
        Assert.Equal(100,p.Rumble);
        p.Buttons[DeckButton.A|DeckButton.L3]=ActionId.KeyX;
        Assert.Throws<InvalidDataException>(p.Validate);
        var large=FilePath("large.json");
        using(var output=File.Create(large)) output.SetLength(2*1024*1024+1);
        Assert.Throws<InvalidDataException>(()=>SettingsFile.Read<Profile>(large,x=>x.Validate()));
    }

    [Theory]
    [InlineData("Valve","Jupiter","",DeckModel.Lcd)]
    [InlineData("Valve Corporation","Steam Deck","Galileo",DeckModel.Oled)]
    [InlineData("VALVE"," galileo ","",DeckModel.Oled)]
    [InlineData("Valve","Steam Deck","JUPITER",DeckModel.Lcd)]
    [InlineData("Other","Galileo","Jupiter",DeckModel.Unknown)]
    [InlineData("OtherValve","Galileo","Jupiter",DeckModel.Unknown)]
    [InlineData("Valve","Other","",DeckModel.Unknown)]
    [InlineData("","","",DeckModel.Unknown)]
    public void ModelRequiresExactDeckAndValveIdentity(string maker,string model,string board,DeckModel expected)
        => Assert.Equal(expected,Machine.Model(maker,model,board));

    [Theory]
    [InlineData(DeckModel.Unknown,true,0)]
    [InlineData((DeckModel)42,true,0)]
    [InlineData(DeckModel.Lcd,true,6)]
    [InlineData(DeckModel.Oled,true,7)]
    [InlineData(DeckModel.Oled,false,7)]
    public void OnlyExpectedValveArchives(DeckModel model,bool win11,int count)
    {
        var packages=DriverCatalog.For(model,win11);
        Assert.Equal(count,packages.Length);
        Assert.Equal(count,packages.Select(p=>p.Id).Distinct().Count());
        foreach(var p in packages)
        {
            Assert.Equal("https",p.Source.Scheme);
            Assert.Equal("steamdeck-packages.steamos.cloud",p.Source.Host);
            Assert.Equal(32,Convert.FromHexString(p.Hash).Length);
            Assert.True(p.Size>0);
            Assert.Equal(Path.GetFileName(p.FileName),p.FileName);
            Assert.EndsWith(".zip",p.FileName);
            Assert.True(p.IsInf || Path.GetFileName(p.Entry).Equals("setup.exe",StringComparison.OrdinalIgnoreCase));
            Assert.True(Version.TryParse(p.Version,out _));
            Assert.True(p.Matches(p.Match.Split('|')[0].ToLowerInvariant()+"&EXTRA",p.DeviceClass.ToLowerInvariant()));
            Assert.False(p.Matches(p.Match.Split('|')[0],"UNRELATED"));
        }
        if (model==DeckModel.Oled)
            Assert.Contains(win11?"/win11/":"/win10/",packages.Single(p=>p.Id=="wifi-oled").Entry);
    }

    private static MemoryStream Zip(params string[] entries)
    {
        var result = new MemoryStream();
        using (var zip = new ZipArchive(result,ZipArchiveMode.Create,true))
        {
            foreach (var name in entries)
            {
                var file=zip.CreateEntry(name);
                using var stream=file.Open();
                stream.Write(Encoding.ASCII.GetBytes("fixture"));
            }
        }
        result.Position=0;
        return result;
    }

    [Theory]
    [InlineData("../outside.txt")] [InlineData(@"..\outside.txt")] [InlineData("C:/boot.txt")]
    [InlineData("/etc/passwd")] [InlineData("files/./foo")] [InlineData("files/abc:xyz")]
    [InlineData("ambiguous.")] [InlineData("name ")] [InlineData("SETUP.EXE")]
    public void RejectsAmbiguousAndEscapingPaths(string badName)
    {
        using var file=Zip("setup.exe",badName);
        using var zip=new ZipArchive(file);
        Assert.Throws<InvalidDataException>(()=>DriverFiles.CheckArchive(zip,"setup.exe"));
    }

    [Fact]
    public async Task ReusesOnlyVerifiedFilesAndExtractsKnownEntry()
    {
        using var fixture=Zip("device/driver.inf","device/driver.sys");
        var bytes=fixture.ToArray();
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        var package=DriverCatalog.For(DeckModel.Lcd,true)[1] with
            {Archive="test%20package.zip",Hash=hash,Size=bytes.Length,Entry="device/driver.inf"};
        string archive=FilePath("test package.zip");
        await File.WriteAllBytesAsync(archive,bytes);
        Assert.Equal(archive,await DriverFiles.GetAsync(package,_folder.FullName,null,default));
        string stage=FilePath("stage");
        var path=await DriverFiles.ExtractVerifiedAsync(package,archive,stage,default);
        Assert.Equal("fixture",await File.ReadAllTextAsync(path));
        await Assert.ThrowsAsync<IOException>(()=>DriverFiles.ExtractVerifiedAsync(package,archive,stage,default));
        bytes[5]^=0xff;
        await File.WriteAllBytesAsync(archive,bytes);
        await Assert.ThrowsAsync<InvalidDataException>(()=>DriverFiles.GetAsync(package,_folder.FullName,null,default));
        await Assert.ThrowsAsync<InvalidDataException>(()=>DriverFiles.ExtractVerifiedAsync(package,archive,FilePath("bad"),default));
        Assert.False(Directory.Exists(FilePath("bad")));
        await Assert.ThrowsAsync<InvalidDataException>(()=>DriverFiles.VerifyAsync(fixture,bytes.Length+1,hash));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>DriverFiles.VerifyAsync(fixture,bytes.Length,hash,new CancellationToken(true)));
    }
}
