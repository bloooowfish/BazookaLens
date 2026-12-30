using System.Runtime.InteropServices;
using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed unsafe class ReShadeRuntimeDofReaderTests
{
    [Fact]
    public void ReadsBothEnabledDofsThroughNativeSdkSignatures()
    {
        using var runtime = new Runtime();
        var profile = ReShadeRuntimeDofReader.Read(runtime.Address);
        Assert.True(profile.Available);
        Assert.False(profile.Loading);
        Assert.Collection(profile.Effects,
            adof => { Assert.Equal("ADOF", adof.Name); Assert.Equal(0.01f, adof.Blend, 5); Assert.Equal(2010ul, adof.FocusView); },
            cinematic => { Assert.Equal("CinematicDOF", cinematic.Name); Assert.Equal(0.2f, cinematic.Blend); Assert.Equal(2020ul, cinematic.FocusView); });
        Assert.Equal(["ADOF", "CinematicDOF"], profile.ActiveTechniques);
        Assert.True(ReShadeRuntimeDofReader.MatchesWindow(runtime.Address, 123));
        Assert.False(ReShadeRuntimeDofReader.MatchesWindow(runtime.Address, 124));
        Assert.True(ReShadeRuntimeDofReader.EffectsEnabled(runtime.Address));
    }

    [Fact]
    public void DisabledTechniquesDoNotContributeFocusWait()
    {
        using var runtime = new Runtime();
        runtime.State->Enabled = 0;
        var profile = ReShadeRuntimeDofReader.Read(runtime.Address);
        Assert.Empty(profile.Effects);
        Assert.Empty(profile.ActiveTechniques);
    }

    [Fact]
    public void CollectsEnabledNonDofTechniquesForStatelessClassification()
    {
        using var runtime = new Runtime();
        runtime.State->NonDofMode = 1;
        var statelessProfile = ReShadeRuntimeDofReader.Read(runtime.Address);
        Assert.Empty(statelessProfile.Effects);
        Assert.Equal(["Levels", "CAS"], statelessProfile.ActiveTechniques);
        Assert.True(statelessProfile.AllTechniquesStateless);

        runtime.State->NonDofMode = 2;
        var temporalProfile = ReShadeRuntimeDofReader.Read(runtime.Address);
        Assert.Empty(temporalProfile.Effects);
        Assert.Equal(["Levels", "MXAO"], temporalProfile.ActiveTechniques);
        Assert.False(temporalProfile.AllTechniquesStateless);
    }

    [Fact]
    public void LoadingRuntimeDoesNotExposeStaleShaderHandles()
    {
        using var runtime = new Runtime();
        runtime.State->Loading = 1;
        Assert.True(ReShadeRuntimeDofReader.Read(runtime.Address).Loading);
    }

    private struct MockState
    {
        public nint* Table;
        public byte Enabled;
        public byte Loading;
        public byte DuplicateMode;
        public byte NonDofMode;
    }

    private sealed class Runtime : IDisposable
    {
        public MockState* State { get; }
        public nint Address => (nint)this.State;
        public Runtime()
        {
            this.State = (MockState*)NativeMemory.AllocZeroed((nuint)sizeof(MockState));
            this.State->Table = (nint*)NativeMemory.AllocZeroed(71, (nuint)sizeof(nint));
            this.State->Enabled = 1;
            var table = this.State->Table;
            table[4] = (nint)(delegate* unmanaged<nint, nint>)&Window;
            table[20] = (nint)(delegate* unmanaged<nint, ulong*, byte*, byte*, ulong*>)&Find;
            table[28] = (nint)(delegate* unmanaged<nint, ulong, byte*, nuint, nuint, void>)&Bool;
            table[29] = (nint)(delegate* unmanaged<nint, ulong, float*, nuint, nuint, void>)&Float;
            table[37] = (nint)(delegate* unmanaged<nint, ulong*, byte*, byte*, ulong*>)&Find;
            table[45] = (nint)(delegate* unmanaged<nint, ulong, ulong*, ulong*, void>)&View;
            table[47] = (nint)(delegate* unmanaged<nint, byte*, delegate* unmanaged<nint, ulong, nint, void>, nint, void>)&Enumerate;
            table[49] = (nint)(delegate* unmanaged<nint, ulong, byte*, nuint*, void>)&Name;
            table[70] = (nint)(delegate* unmanaged<nint, ulong, byte*, nuint*, void>)&File;
            table[55] = (nint)(delegate* unmanaged<nint, ulong, byte>)&Enabled;
            table[60] = (nint)(delegate* unmanaged<nint, byte>)&EffectsEnabled;
        }
        public void Dispose() { NativeMemory.Free(this.State->Table); NativeMemory.Free(this.State); }
    }

    [UnmanagedCallersOnly] private static nint Window(nint runtime) => 123;
    [UnmanagedCallersOnly] private static byte EffectsEnabled(nint runtime) => 1;
    [UnmanagedCallersOnly]
    private static byte Enabled(nint runtime, ulong handle)
    {
        var state = (MockState*)runtime;
        if (state->NonDofMode != 0)
            return handle == 12 ? (byte)0 : (byte)1;

        return handle == 1 && state->DuplicateMode == 1 ? (byte)0 : state->Enabled;
    }
    [UnmanagedCallersOnly] private static void Bool(nint runtime, ulong handle, byte* values, nuint count, nuint index) => *values = 1;
    [UnmanagedCallersOnly] private static void Float(nint runtime, ulong handle, float* values, nuint count, nuint index) => *values = handle == 101 ? 0.1f : 0.2f;
    [UnmanagedCallersOnly] private static void View(nint runtime, ulong handle, ulong* view, ulong* srgb) => *view = handle * 10;
    [UnmanagedCallersOnly]
    private static void Enumerate(nint runtime, byte* effect, delegate* unmanaged<nint, ulong, nint, void> callback, nint state)
    {
        var mock = (MockState*)runtime;
        if (mock->Loading != 0)
            return;
        if (mock->NonDofMode != 0)
        {
            callback(runtime, 10, state);
            callback(runtime, 11, state);
            callback(runtime, 12, state);
            return;
        }
        callback(runtime, 1, state);
        callback(runtime, 2, state);
        if (mock->DuplicateMode != 0)
            callback(runtime, 3, state);
    }
    [UnmanagedCallersOnly]
    private static void Name(nint r, ulong handle, byte* value, nuint* size)
    {
        var mock = (MockState*)r;
        if (mock->NonDofMode != 0)
        {
            var nonDof = handle switch
            {
                10 => "Levels"u8,
                11 => mock->NonDofMode == 1 ? "CAS"u8 : "MXAO"u8,
                _ => "RTGI"u8,
            };
            WriteName(nonDof, value, size);
            return;
        }

        WriteName(handle == 2 ? "CinematicDOF"u8 : "ADOF"u8, value, size);
    }
    [UnmanagedCallersOnly]
    private static void File(nint r, ulong handle, byte* value, nuint* size) =>
        WriteName(handle == 2 ? "Cine.fx"u8 : handle == 3 ? "Copy.fx"u8 : "Original.fx"u8, value, size);
    private static void WriteName(ReadOnlySpan<byte> text, byte* value, nuint* size)
    {
        if (value == null) { *size = (nuint)text.Length + 1; return; }
        var count = Math.Min((int)*size - 1, text.Length);
        text[..count].CopyTo(new Span<byte>(value, count));
        value[count] = 0;
        *size = (nuint)count;
    }

    [UnmanagedCallersOnly]
    private static ulong* Find(nint runtime, ulong* result, byte* effect, byte* name)
    {
        *result = (Marshal.PtrToStringUTF8((nint)effect), Marshal.PtrToStringUTF8((nint)name)) switch
        {
            ("Original.fx" or "Copy.fx", "fADOF_AutofocusSpeed") => 101,
            ("Cine.fx", "UseAutoFocus") => 102,
            ("Cine.fx", "AutoFocusTransitionSpeed") => 103,
            ("Original.fx", "ADOF_FocusTex") => 201,
            ("Cine.fx", "texCDCurrentFocus") => 202,
            ("Copy.fx", "ADOF_FocusTex") => 203,
            _ => 0,
        };
        return result;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void ReadsEnabledCopiesAndTheirOwnVariables(byte mode, int count)
    {
        using var runtime = new Runtime();
        runtime.State->DuplicateMode = mode;
        var copies = ReShadeRuntimeDofReader.Read(runtime.Address).Effects.Where(e => e.Name == "ADOF").ToArray();
        Assert.Equal(count, copies.Length);
        Assert.Contains(copies, effect => effect.EffectFile == "Copy.fx" && effect.FocusView == 2030 && effect.Technique == 3);
    }
}
