using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

public readonly record struct PacketFieldEntry(FieldInfo Field, string Path, int Offset, int Depth)
{
    public Type FieldType => Field.FieldType;
    public string LeafName => Field.Name;
}

public static class PacketFieldFlattener
{
    private const int MaxDepth = 6;

    public static List<PacketFieldEntry> Flatten(Type rootType)
    {
        var results = new List<PacketFieldEntry>();
        var stack = new HashSet<Type>();
        Collect(rootType, string.Empty, 0, 0, stack, results);

        return results
            .OrderBy(entry => entry.Offset)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();
    }

    public static bool IsFixedArrayLike(Type type)
    {
        var name = type.Name;
        return name.Contains("e__FixedBuffer", StringComparison.Ordinal)
            || name.Contains("FixedSizeArray", StringComparison.OrdinalIgnoreCase)
            || name.Contains("InlineArray", StringComparison.OrdinalIgnoreCase)
            || (type.IsNestedPublic && name.Contains("<", StringComparison.Ordinal));
    }

    private static void Collect(
        Type type,
        string pathPrefix,
        int baseOffset,
        int depth,
        HashSet<Type> stack,
        List<PacketFieldEntry> results)
    {
        if (depth > MaxDepth || !stack.Add(type))
            return;

        try
        {
            var fields = GetFieldsWithOffset(type);
            foreach (var (field, relativeOffset) in fields)
            {
                var absoluteOffset = baseOffset + relativeOffset;
                var path = string.IsNullOrEmpty(pathPrefix) ? field.Name : $"{pathPrefix}.{field.Name}";
                var fieldType = field.FieldType;

                if (CanExpand(fieldType, depth + 1, stack))
                {
                    Collect(fieldType, path, absoluteOffset, depth + 1, stack, results);
                    continue;
                }

                results.Add(new PacketFieldEntry(field, path, absoluteOffset, depth));
            }
        }
        finally
        {
            _ = stack.Remove(type);
        }
    }

    private static bool CanExpand(Type type, int nextDepth, HashSet<Type> stack)
    {
        if (nextDepth > MaxDepth)
            return false;

        if (!type.IsValueType || type.IsPrimitive || type.IsEnum)
            return false;

        if (stack.Contains(type))
            return false;

        if (type == typeof(decimal)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(TimeSpan)
            || type == typeof(Guid)
            || type == typeof(Vector2)
            || type == typeof(Vector3)
            || type == typeof(Vector4))
            return false;

        if (IsFixedArrayLike(type))
            return false;

        return GetFieldsWithOffset(type).Count > 0;
    }

    private static List<(FieldInfo Field, int Offset)> GetFieldsWithOffset(Type type)
    {
        var fields = type
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(field => !field.IsStatic)
            .Select(field => new { Field = field, HasOffset = TryGetFieldOffset(type, field, out var offset), Offset = offset })
            .Where(item => item.HasOffset)
            .OrderBy(item => item.Offset)
            .ThenBy(item => item.Field.Name, StringComparer.Ordinal)
            .Select(item => (item.Field, item.Offset))
            .ToList();

        return fields;
    }

    private static bool TryGetFieldOffset(Type declaringType, FieldInfo field, out int offset)
    {
        var fieldOffset = field.GetCustomAttribute<FieldOffsetAttribute>(inherit: false);
        if (fieldOffset != null)
        {
            offset = fieldOffset.Value;
            return true;
        }

        try
        {
            offset = checked((int)Marshal.OffsetOf(declaringType, field.Name));
            return true;
        }
        catch
        {
            offset = 0;
            return false;
        }
    }
}
