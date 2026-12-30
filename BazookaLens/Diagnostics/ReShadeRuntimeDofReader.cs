using System.Runtime.InteropServices;
using System.Text;

namespace BazookaLens.Diagnostics;

// Minimal read-only x64 binding. The slots (including api_object/device_object)
// were checked against the official v6.0.1 through v6.8.x SDK headers:
// https://github.com/crosire/reshade/blob/v6.6.2/include/reshade_api.hpp
// Unknown layouts use a conservative frame budget without calling virtual methods.
internal static unsafe class ReShadeRuntimeDofReader
{
    private const int MaxCollectedTechniques = 256;
    private const string OverflowTechniqueSentinel = "<overflow>";

    public static bool Supports(Version? version) => version is { Major: 6, Minor: >= 0 and <= 8 };

    public static bool MatchesWindow(nint runtime, nint window) => window == 0 ||
        ((delegate* unmanaged<nint, nint>)(*(nint**)runtime)[4])(runtime) == window;

    public static bool EffectsEnabled(nint runtime) =>
        ((delegate* unmanaged<nint, byte>)(*(nint**)runtime)[60])(runtime) != 0;

    public static ReShadeDofProfile Read(nint runtime)
    {
        var enumeration = new Enumeration();
        var handle = GCHandle.Alloc(enumeration);
        try
        {
            ((delegate* unmanaged<nint, byte*, delegate* unmanaged<nint, ulong, nint, void>, nint, void>)(*(nint**)runtime)[47])(
                runtime, null, &CollectTechnique, GCHandle.ToIntPtr(handle));
        }
        finally { handle.Free(); }
        if (enumeration.Error is not null)
            throw new InvalidOperationException("Could not enumerate active ReShade techniques.", enumeration.Error);
        if (!enumeration.HasTechniques)
            return new(true, true, [], []);

        var effects = new List<ReShadeDofState>();
        foreach (var group in enumeration.Dofs.GroupBy(t => (t.File, t.Name)))
        {
            foreach (var technique in group.Where(t => t.Enabled))
            {
                if (group.Count() != 1)
                    throw new InvalidOperationException($"ReShade cannot distinguish two copies of {technique.Name} in {technique.File}.");
                var file = Encoding.UTF8.GetBytes(technique.File + "\0");
                fixed (byte* filename = file)
                {
                    if (technique.Name == "ADOF")
                    {
                        var speed = ReadFloat(runtime, filename, "fADOF_AutofocusSpeed"u8);
                        effects.Add(new(technique.Name, Math.Clamp(speed * speed, 0, 1),
                            FindFocusView(runtime, filename, "ADOF_FocusTex"u8), technique.File, technique.Handle));
                    }
                    else
                    {
                        var autofocus = ReadBool(runtime, filename, "UseAutoFocus"u8, "CinematicDOF::UseAutoFocus"u8);
                        var speed = autofocus ? ReadFloat(runtime, filename, "AutoFocusTransitionSpeed"u8, "CinematicDOF::AutoFocusTransitionSpeed"u8) : 1;
                        effects.Add(new(technique.Name, speed, FindFocusView(runtime, filename, "texCDCurrentFocus"u8,
                            "CinematicDOF::texCDCurrentFocus"u8), technique.File, technique.Handle));
                    }
                }
            }
        }
        if (enumeration.EnabledTechniquesOverflowed)
            enumeration.EnabledTechniques.Add(OverflowTechniqueSentinel);
        return new(true, false, effects.ToArray(), enumeration.EnabledTechniques.ToArray());
    }

    private sealed class Enumeration
    {
        public bool HasTechniques;
        public bool EnabledTechniquesOverflowed;
        public Exception? Error;
        public readonly List<(ulong Handle, string Name, string File, bool Enabled)> Dofs = [];
        public readonly List<string> EnabledTechniques = [];
    }

    [UnmanagedCallersOnly]
    private static void CollectTechnique(nint runtime, ulong technique, nint state)
    {
        var result = (Enumeration)GCHandle.FromIntPtr(state).Target!;
        try
        {
            result.HasTechniques = true;
            // get_technique_name truncates and terminates the supplied buffer.
            byte* bytes = stackalloc byte[128];
            nuint length = 128;
            var table = *(nint**)runtime;
            ((delegate* unmanaged<nint, ulong, byte*, nuint*, void>)table[49])(runtime, technique, bytes, &length);
            var safeLength = (int)Math.Min(length, 128);
            var name = new ReadOnlySpan<byte>(bytes, safeLength);
            var nullIndex = name.IndexOf((byte)0);
            if (nullIndex >= 0)
                name = name[..nullIndex];

            var enabled = ((delegate* unmanaged<nint, ulong, byte>)table[55])(runtime, technique) != 0;
            if (enabled)
            {
                if (result.EnabledTechniques.Count < MaxCollectedTechniques)
                {
                    var techniqueName = Encoding.UTF8.GetString(name);
                    if (!string.IsNullOrWhiteSpace(techniqueName))
                        result.EnabledTechniques.Add(techniqueName);
                }
                else
                {
                    result.EnabledTechniquesOverflowed = true;
                }
            }

            string kind;
            if (name.SequenceEqual("ADOF"u8))
                kind = "ADOF";
            else if (name.SequenceEqual("CinematicDOF"u8))
                kind = "CinematicDOF";
            else
                return;
            var getFile = (delegate* unmanaged<nint, ulong, byte*, nuint*, void>)table[70];
            nuint size = 0;
            getFile(runtime, technique, null, &size);
            if (size < 2 || size > 32768)
                throw new InvalidOperationException("ReShade returned an invalid effect filename.");
            var file = new byte[size];
            fixed (byte* buffer = file)
                getFile(runtime, technique, buffer, &size);
            result.Dofs.Add((technique, kind, Encoding.UTF8.GetString(file, 0, checked((int)size)), enabled));
        }
        catch (Exception ex) { result.Error = ex; } // Never unwind through the native callback.
    }

    private static ulong Find(nint runtime, int slot, byte* file, ReadOnlySpan<byte> name)
    {
        // In the Windows x64 C++ member ABI a struct return uses caller-provided
        // storage after 'this', including ReShade's one-uint64 handle structs.
        ulong result = 0;
        fixed (byte* value = name)
            ((delegate* unmanaged<nint, ulong*, byte*, byte*, ulong*>)(*(nint**)runtime)[slot])(runtime, &result, file, value);
        return result;
    }

    private static ulong FindRequired(nint runtime, int slot, byte* file, ReadOnlySpan<byte> name, ReadOnlySpan<byte> alternate)
    {
        var handle = Find(runtime, slot, file, name);
        if (handle == 0 && !alternate.IsEmpty)
            handle = Find(runtime, slot, file, alternate);
        return handle != 0 ? handle : throw new InvalidOperationException("The active DOF does not expose its focus state. Capture was stopped to avoid saving an unfocused image.");
    }

    private static float ReadFloat(nint runtime, byte* file, ReadOnlySpan<byte> name, ReadOnlySpan<byte> alternate = default)
    {
        var handle = FindRequired(runtime, 20, file, name, alternate);
        float value = 0;
        ((delegate* unmanaged<nint, ulong, float*, nuint, nuint, void>)(*(nint**)runtime)[29])(runtime, handle, &value, 1, 0);
        return value;
    }

    private static bool ReadBool(nint runtime, byte* file, ReadOnlySpan<byte> name, ReadOnlySpan<byte> alternate = default)
    {
        var handle = FindRequired(runtime, 20, file, name, alternate);
        byte value = 0;
        ((delegate* unmanaged<nint, ulong, byte*, nuint, nuint, void>)(*(nint**)runtime)[28])(runtime, handle, &value, 1, 0);
        return value != 0;
    }

    private static ulong FindFocusView(nint runtime, byte* file, ReadOnlySpan<byte> name, ReadOnlySpan<byte> alternate = default)
    {
        var handle = FindRequired(runtime, 37, file, name, alternate);
        ulong view = 0;
        ((delegate* unmanaged<nint, ulong, ulong*, ulong*, void>)(*(nint**)runtime)[45])(runtime, handle, &view, null);
        return view;
    }
}
