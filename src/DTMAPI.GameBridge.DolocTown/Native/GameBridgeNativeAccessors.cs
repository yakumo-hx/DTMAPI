using System;
using System.Linq.Expressions;
using System.Reflection;

namespace DTMAPI.GameBridge.DolocTown
{
    internal static class GameBridgeNativeAccessors
    {
        internal static MemberInfo? FindMember(Type? type, string name, bool isStatic = false)
        {
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            for (Type? current = type; current != null; current = current.BaseType)
            {
                FieldInfo? field = current.GetField(name, flags | BindingFlags.DeclaredOnly);
                if (field != null)
                    return field;
                PropertyInfo? property = current.GetProperty(name, flags | BindingFlags.DeclaredOnly);
                if (property?.GetGetMethod(true) != null)
                    return property;
            }
            return null;
        }

        internal static Func<object?>? CreateStaticObjectGetter(MemberInfo? member)
        {
            if (!TryGetMemberType(member, out Type? valueType) || valueType!.IsValueType)
                return null;
            Expression read = MakeRead(member!, null);
            return Expression.Lambda<Func<object?>>(Expression.Convert(read, typeof(object))).Compile();
        }

        internal static Func<bool>? CreateStaticBoolGetter(MemberInfo? member)
        {
            if (!TryGetMemberType(member, out Type? valueType) || valueType != typeof(bool))
                return null;
            return Expression.Lambda<Func<bool>>(MakeRead(member!, null)).Compile();
        }

        internal static Func<object, object?>? CreateObjectGetter(MemberInfo? member)
        {
            if (!TryGetMemberType(member, out Type? valueType) || valueType!.IsValueType)
                return null;
            ParameterExpression instance = Expression.Parameter(typeof(object), "instance");
            Expression read = MakeRead(member!, Expression.Convert(instance, member!.DeclaringType!));
            return Expression.Lambda<Func<object, object?>>(Expression.Convert(read, typeof(object)), instance).Compile();
        }

        private static Expression MakeRead(MemberInfo member, Expression? instance)
        {
            return member is FieldInfo field
                ? Expression.Field(instance, field)
                : Expression.Property(instance, (PropertyInfo)member);
        }

        private static bool TryGetMemberType(MemberInfo? member, out Type? valueType)
        {
            valueType = member is FieldInfo field ? field.FieldType : (member as PropertyInfo)?.PropertyType;
            return valueType != null;
        }

    }
}
