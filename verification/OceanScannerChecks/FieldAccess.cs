// The BepInEx version of Harmony needs Mono. Use CoreCLR field references
// to the same native cache fields, without patching any live methods.
using System.Reflection;
using System.Reflection.Emit;

namespace HarmonyLib;

internal static class AccessTools
{
    internal delegate ref F FieldRef<T, F>(T instance);
    internal static FieldRef<T, F> FieldRefAccess<T, F>(string name)
    {
        var field = typeof(T).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.FieldType != typeof(F)) throw new MissingFieldException(typeof(T).Name, name);
        var method = new DynamicMethod(name, typeof(F).MakeByRefType(), [typeof(T)], true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, field);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<FieldRef<T, F>>();
    }
    internal static MethodInfo DeclaredMethod(Type t, string name, Type[] args) => throw new NotSupportedException();
}

internal record HarmonyMethod(Type Owner, string Name);
internal record Harmony(string Id)
{
    internal void Patch(MethodInfo target, HarmonyMethod postfix) => throw new NotSupportedException();
    internal void UnpatchSelf() => throw new NotSupportedException();
}
