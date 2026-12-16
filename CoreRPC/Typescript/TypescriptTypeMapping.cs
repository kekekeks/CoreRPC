using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using CoreRPC.ThirdParty.Nullability;
using Newtonsoft.Json.Linq;

namespace CoreRPC.Typescript
{
    class TypescriptTypeMapping
    {
        private const string NullSuffix = " | null";
        private readonly TypescriptGenerationOptions _opts;

        public TypescriptTypeMapping(TypescriptGenerationOptions opts)
        {
            _opts = opts;
        }

        private readonly Dictionary<Type, string> _processedTypes = new Dictionary<Type, string>();
        private readonly HashSet<string> _usedNames = new HashSet<string>();
        private readonly StringBuilder _builder = new StringBuilder();
        private readonly NullabilityInfoContext _nullability = new NullabilityInfoContext();
        public override string ToString() => _builder.ToString();

        string MapComplexType(Type type)
        {
            if (_processedTypes.TryGetValue(type, out var name))
                return name;
            
            name = _opts.DtoClassNamingPolicy(type);
            name = name.Split('`')[0];
            if (_usedNames.Contains(name))
                throw new InvalidProgramException(name + " is already in use");
            _processedTypes[type] = name;

            var code = new TypescriptCodeBuilder();
            var typeInfo = type.GetTypeInfo();
            if (typeInfo.IsInterface || typeInfo.IsClass)
            {
                var tsName = name;
                if (typeInfo.IsGenericTypeDefinition)
                {
                    tsName = name +
                             "<" + string.Join(",", type.GetGenericArguments().Select(a => a.Name)) + ">";
                }

                code.BeginInterface(tsName);
                foreach (var p in type.GetProperties())
                {
                    if (p.GetAccessors(false).Any(x => x.IsStatic))
                        continue;

                    if (Attribute.IsDefined(p, typeof(TsIgnoreAttribute)))
                        continue;

                    var typeName = MapPropertyType(p);
                    code.AppendInterfaceProperty(_opts.DtoFieldNamingPolicy(p.Name), typeName);
                }

                code.End();
            }
            else if (typeInfo.IsEnum)
            {
                code.BeginEnum(name);
                foreach (var en in Enum.GetNames(type))
                    code.AppendEnumValue(en, en);
                code.End();
            }
            else throw new InvalidProgramException($"Don't know how to convert {type.FullName} to typescript");

            _builder.AppendLine(code.ToString());
            return name;
        }

        string MapGenericType(Type type, NullabilityInfo nullability)
        {
            var def = MapComplexType(type.GetGenericTypeDefinition());
            var args = type.GetGenericArguments()
                .Select((a, i) => MapType(a, nullability?.GenericTypeArguments[i]));
            return def + "<" + string.Join(",", args) + ">";
        }

        // Finds nullability of type arguments of an interface implemented by the type,
        // e. g. of IEnumerable<string?> for List<string?>
        static NullabilityInfo[] GetInterfaceArguments(Type type, Type iface, NullabilityInfo nullability)
        {
            if (nullability != null)
            {
                if (type == iface)
                    return nullability.GenericTypeArguments;
                if (type.IsArray)
                    return new[] {nullability.ElementType};
                if (type.IsConstructedGenericType)
                    foreach (var candidate in type.GetGenericTypeDefinition().GetInterfaces())
                    {
                        if (!candidate.IsGenericType ||
                            candidate.GetGenericTypeDefinition() != iface.GetGenericTypeDefinition())
                            continue;
                        var substituted = Substitute(candidate, nullability);
                        if (substituted.Type == iface)
                            return substituted.GenericTypeArguments;
                    }
            }

            return new NullabilityInfo[iface.GetGenericArguments().Length];
        }

        // Replaces generic parameters in the open type with type arguments of the owner
        static NullabilityInfo Substitute(Type open, NullabilityInfo owner)
        {
            if (open.IsGenericParameter)
                return owner.GenericTypeArguments[open.GenericParameterPosition];

            NullabilityInfo element = null;
            var args = new NullabilityInfo[0];
            var type = open;
            if (open.IsArray)
            {
                element = Substitute(open.GetElementType(), owner);
                var rank = open.GetArrayRank();
                type = rank == 1 ? element.Type.MakeArrayType() : element.Type.MakeArrayType(rank);
            }
            else if (open.IsGenericType)
            {
                args = open.GetGenericArguments().Select(a => Substitute(a, owner)).ToArray();
                type = open.GetGenericTypeDefinition().MakeGenericType(args.Select(a => a.Type).ToArray());
            }

            return new NullabilityInfo(type, NullabilityState.Unknown, NullabilityState.Unknown, element, args);
        }

        string MapTypeNameInternal(Type t, NullabilityInfo nullability)
        {
            if (t.IsGenericParameter)
                return t.Name;
            
            var customName = _opts?.CustomTsTypeMapping?.Invoke(t, MapType);
            if (customName != null)
                return customName;
            var mappedType = _opts?.CustomTypeMapping?.Invoke(t);
            if (mappedType != null)
                return MapType(mappedType);
            
            var info = t.GetTypeInfo();
            if (info.IsGenericType && info.GetGenericTypeDefinition() == typeof(Nullable<>))
                return MapTypeName(Nullable.GetUnderlyingType(t), nullability) + NullSuffix;
            if (typeof(JToken).IsAssignableFrom(t))
                return "any";
            if (t == typeof(object))
                return "object";
            if (t == typeof(string))
                return "string";
            if (t == typeof(void))
                return "void";
            if (info.IsPrimitive)
            {
                if (t == typeof(bool))
                    return "boolean";
                return "number";
            }

            var allInterfaces = t.GetInterfaces().Concat(new[] {t}).ToList();
            var dic = allInterfaces.FirstOrDefault(i =>
                i.IsConstructedGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));
            if (dic != null)
            {
                var ga = dic.GetGenericArguments();
                var value = MapType(ga[1], GetInterfaceArguments(t, dic, nullability)[1]);
                return $"{{[key: {MapType(ga[0])}] : {value}}}";
            }
            
            var enumerable = allInterfaces.FirstOrDefault(i =>
                i.IsConstructedGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
            if (enumerable != null)
            {
                var element = MapType(enumerable.GetGenericArguments()[0],
                    GetInterfaceArguments(t, enumerable, nullability)[0]);
                return (element.EndsWith(NullSuffix) ? "(" + element + ")" : element) + "[]";
            }

            if (t.IsConstructedGenericType)
                return MapGenericType(t, nullability);
            
            return MapComplexType(t);
        }
        
        string MapTypeName(Type t, NullabilityInfo nullability)
        {
            // The name depends on the usage site if there are nested types with their own nullability
            if (nullability != null && (nullability.ElementType != null || nullability.GenericTypeArguments.Length != 0))
                return MapTypeNameInternal(t, nullability);

            if (_processedTypes.TryGetValue(t, out var name))
                return name;
            return _processedTypes[t] = MapTypeNameInternal(t, null);
        }

        string MapType(Type t, NullabilityInfo nullability, NullabilityState state)
        {
            var name = MapTypeName(t, nullability);
            if (state != NullabilityState.Nullable || t.IsValueType || name == "any" || name.EndsWith(NullSuffix))
                return name;
            return name + NullSuffix;
        }

        string MapType(Type t, NullabilityInfo nullability) =>
            MapType(t, nullability, nullability?.ReadState ?? NullabilityState.Unknown);

        public string MapType(Type t) => MapType(t, null);

        string MapPropertyType(PropertyInfo property)
        {
            if (!_opts.UseNullableReferenceTypes)
                return MapType(property.PropertyType);
            var info = _nullability.Create(property);
            return MapType(property.PropertyType, info, property.CanRead ? info.ReadState : info.WriteState);
        }

        public string MapParameterType(ParameterInfo parameter)
        {
            if (!_opts.UseNullableReferenceTypes)
                return MapType(parameter.ParameterType);
            var info = _nullability.Create(parameter);
            return MapType(parameter.ParameterType, info, info.WriteState);
        }

        public string MapReturnType(MethodInfo method)
        {
            var type = method.ReturnType;
            if (type == typeof(Task))
                return MapType(typeof(void));

            var info = _opts.UseNullableReferenceTypes ? _nullability.Create(method.ReturnParameter) : null;
            if (type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                type = type.GetGenericArguments()[0];
                info = info?.GenericTypeArguments[0];
            }

            return MapType(type, info);
        }
    }
}