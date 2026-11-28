using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

// TTLan.Patcher - injects the LAN mode hooks into ToothAndTail.exe.
//
//   TTLan.Patcher <game dir> <TTLan.dll>        patch (keeps ToothAndTail.exe.orig as backup)
//   TTLan.Patcher <game dir> --restore          restore the original exe
//
// The patch is always applied to the pristine ToothAndTail.exe.orig, so running it again is safe.

const string ExeName = "ToothAndTail.exe";

// Release usage: unpack next to ToothAndTail.exe and run without arguments (or with --restore).
string baseDir = AppContext.BaseDirectory;
if (args.Length == 0)
{
    args = new[] { baseDir, Path.Combine(baseDir, "TTLan.dll") };
}
else if (args.Length == 1 && args[0] == "--restore")
{
    args = new[] { baseDir, "--restore" };
}

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: TTLan.Patcher [<game dir> <TTLan.dll | --restore>]");
    return 2;
}

string gameDir = Path.GetFullPath(args[0]);
string exePath = Path.Combine(gameDir, ExeName);
string origPath = exePath + ".orig";

if (!File.Exists(exePath) && !File.Exists(origPath))
{
    Console.Error.WriteLine($"{ExeName} nicht gefunden in {gameDir}");
    return 1;
}

if (args[1] == "--restore")
{
    if (!File.Exists(origPath))
    {
        Console.Error.WriteLine("Keine Sicherung (ToothAndTail.exe.orig) vorhanden - nichts zu tun.");
        return 1;
    }
    File.Copy(origPath, exePath, overwrite: true);
    File.Delete(origPath);
    string modDll = Path.Combine(gameDir, "TTLan.dll");
    if (File.Exists(modDll))
    {
        File.Delete(modDll);
    }
    Console.WriteLine("Original wiederhergestellt.");
    return 0;
}

string modPath = Path.GetFullPath(args[1]);
if (!File.Exists(modPath))
{
    Console.Error.WriteLine($"Mod-DLL nicht gefunden: {modPath}");
    return 1;
}

if (!File.Exists(origPath))
{
    if (IsPatched(exePath))
    {
        Console.Error.WriteLine($"{ExeName} ist bereits gepatcht, aber {origPath} fehlt. Bitte Original wiederherstellen (z.B. GOG 'Verify / Repair').");
        return 1;
    }
    File.Copy(exePath, origPath);
    Console.WriteLine($"Sicherung angelegt: {origPath}");
}

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(gameDir);
resolver.AddSearchDirectory(Path.GetDirectoryName(modPath)!);

using var mod = ModuleDefinition.ReadModule(modPath, new ReaderParameters { AssemblyResolver = resolver });
using var game = ModuleDefinition.ReadModule(origPath, new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Deferred });

var modAsmRef = new AssemblyNameReference(mod.Assembly.Name.Name, mod.Assembly.Name.Version);
game.AssemblyReferences.Add(modAsmRef);

TypeDefinition GameType(string fullName) =>
    game.GetType(fullName) ?? throw new Exception($"Typ {fullName} nicht im Spiel gefunden - andere Spielversion?");

TypeDefinition ModType(string fullName) =>
    mod.GetType(fullName) ?? throw new Exception($"Typ {fullName} nicht in der Mod gefunden");

TypeReference ModTypeRef(TypeDefinition t) => new TypeReference(t.Namespace, t.Name, game, modAsmRef);

var bootstrap = ModType("TTLan.LanBootstrap");
var bootstrapRef = ModTypeRef(bootstrap);
var activeGetter = new MethodReference("get_Active", game.TypeSystem.Boolean, bootstrapRef) { HasThis = false };

// Builds a reference to a static mod method whose signature is (self?, params of target...) -> return of target,
// using the game's own type references so that no self-referencing assembly reference is created.
MethodReference HookRef(TypeReference hookType, string hookName, MethodDefinition target)
{
    var m = new MethodReference(hookName, target.ReturnType, hookType) { HasThis = false };
    if (target.HasThis)
    {
        m.Parameters.Add(new ParameterDefinition(target.DeclaringType));
    }
    foreach (var p in target.Parameters)
    {
        m.Parameters.Add(new ParameterDefinition(p.ParameterType));
    }
    return m;
}

// Prefix: if (LanBootstrap.Active) return Hook(this?, args...);
void Redirect(MethodDefinition target, MethodReference hook)
{
    var body = target.Body;
    body.SimplifyMacros();
    var il = body.GetILProcessor();
    var first = body.Instructions[0];
    il.InsertBefore(first, il.Create(OpCodes.Call, activeGetter));
    il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
    if (target.HasThis)
    {
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
    }
    foreach (var p in target.Parameters)
    {
        il.InsertBefore(first, il.Create(OpCodes.Ldarg, p));
    }
    il.InsertBefore(first, il.Create(OpCodes.Call, hook));
    il.InsertBefore(first, il.Create(OpCodes.Ret));
    body.OptimizeMacros();
    Console.WriteLine($"  Hook: {target.DeclaringType.Name}.{target.Name} -> {hook.DeclaringType.Name}.{hook.Name}");
}

bool SameSignature(MethodDefinition a, MethodDefinition b) =>
    a.ReturnType.FullName == b.ReturnType.FullName &&
    a.Parameters.Count == b.Parameters.Count &&
    a.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(b.Parameters.Select(p => p.ParameterType.FullName));

Console.WriteLine("Patche ToothAndTail.exe ...");

// 1) GameWrapper..ctor: new GalaxyManager(this) -> LanBootstrap.CreatePlatformManager(this)
var gameWrapper = GameType("Armada.GameWrapper");
var galaxyManager = GameType("Armada.Network.GalaxyManager");
var createPm = new MethodReference("CreatePlatformManager", galaxyManager, bootstrapRef) { HasThis = false };
createPm.Parameters.Add(new ParameterDefinition(gameWrapper));
int replaced = 0;
foreach (var ctor in gameWrapper.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.HasBody))
{
    foreach (var ins in ctor.Body.Instructions)
    {
        if (ins.OpCode == OpCodes.Newobj && ins.Operand is MethodReference mr && mr.DeclaringType.FullName == galaxyManager.FullName)
        {
            ins.OpCode = OpCodes.Call;
            ins.Operand = createPm;
            replaced++;
        }
    }
}
if (replaced != 1)
{
    throw new Exception($"Erwartet genau 1 'new GalaxyManager' in GameWrapper..ctor, gefunden: {replaced}");
}
Console.WriteLine("  GameWrapper: new GalaxyManager -> LanBootstrap.CreatePlatformManager");

// 2) PlatformMatchmaking: every public static method that LanMatchmaking implements with the same signature
var pm = GameType("Armada.Network.PlatformMatchmaking");
var lanMm = ModType("TTLan.LanMatchmaking");
var lanMmRef = ModTypeRef(lanMm);
string[] required =
{
    "Init", "RegisterListener", "UnregisterListener", "SubmitSearch", "SubmitCreate", "SubmitJoin", "SubmitLeave",
    "SetJoinable", "SetLobbyAccess", "SendLobbyChatMsg", "GetLobbyData", "GetListLobbyData", "SetLobbyData",
    "GetPlayerData", "SetPlayerData", "GetLobbyMemberData", "SetLobbyMemberData", "GetNumLobbyMembers",
    "GetLobbyMemberLimit", "GetLobbyMemberByIndex", "GetLobbyOwner", "GetLobbyMemberName",
};
var hooked = new HashSet<string>();
foreach (var target in pm.Methods.Where(m => m.IsStatic && m.IsPublic && m.HasBody && !m.IsConstructor))
{
    var impl = lanMm.Methods.FirstOrDefault(m => m.IsStatic && m.IsPublic && m.Name == target.Name && SameSignature(m, target));
    if (impl == null)
    {
        continue;
    }
    Redirect(target, HookRef(lanMmRef, impl.Name, target));
    hooked.Add(target.Name);
}
var missing = required.Where(r => !hooked.Contains(r)).ToList();
if (missing.Count > 0)
{
    throw new Exception("PlatformMatchmaking-Methoden nicht gehookt (Signatur geaendert?): " + string.Join(", ", missing));
}

// 3) Single-method hooks
void HookOne(string typeName, string methodName, string hookName)
{
    var type = GameType(typeName);
    var target = type.Methods.SingleOrDefault(m => m.Name == methodName && m.HasBody)
        ?? throw new Exception($"{typeName}.{methodName} nicht gefunden");
    var hookDef = bootstrap.Methods.SingleOrDefault(m => m.Name == hookName)
        ?? throw new Exception($"LanBootstrap.{hookName} fehlt");
    int expectedParams = target.Parameters.Count + (target.HasThis ? 1 : 0);
    if (hookDef.Parameters.Count != expectedParams || hookDef.ReturnType.FullName != target.ReturnType.FullName)
    {
        throw new Exception($"Signatur von LanBootstrap.{hookName} passt nicht zu {typeName}.{methodName}");
    }
    Redirect(target, HookRef(bootstrapRef, hookName, target));
}

HookOne("Armada.Network.GalaxyManager", "OnOperationalStateChanged", "GalaxyStateChanged");
HookOne("Armada.PlatformManager", "get_ServiceInUse", "ServiceInUse");
HookOne("Armada.Network.LobbyManager", "LeaveAllLobbies", "LeaveAllLobbies");
HookOne("Armada.Network.OnlineLobby", "InviteFriend", "InviteFriend");
HookOne("Armada.Network.OnlineLobby", "get_SupportsInvites", "SupportsInvites");

// marker so that we can detect an already patched exe
game.Resources.Add(new EmbeddedResource("TTLan.Patched", ManifestResourceAttributes.Private, System.Text.Encoding.UTF8.GetBytes("1")));

string tmp = exePath + ".tmp";
game.Write(tmp);
game.Dispose();
File.Copy(tmp, exePath, overwrite: true);
File.Delete(tmp);

string modTarget = Path.Combine(gameDir, Path.GetFileName(modPath));
if (!string.Equals(Path.GetFullPath(modTarget), modPath, StringComparison.Ordinal))
{
    File.Copy(modPath, modTarget, overwrite: true);
}
Console.WriteLine($"Fertig. {ExeName} gepatcht, {Path.GetFileName(modPath)} installiert.");
return 0;

static bool IsPatched(string path)
{
    using var m = ModuleDefinition.ReadModule(path);
    return m.Resources.Any(r => r.Name == "TTLan.Patched") || m.AssemblyReferences.Any(r => r.Name == "TTLan");
}
