using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Saven.Editor
{
    sealed class SavenSaveDataRow
    {
        readonly SavenSaveDataRow _parent;
        readonly FieldInfo _field;
        readonly int _index;
        readonly object _dictionaryKey;
        readonly object _value;
        readonly Type _type;
        readonly bool _writable;
        readonly bool _usesUnityJson;
        readonly string _original;
        SavenSaveDataRow[] _children;

        SavenSaveDataRow(SavenSaveDataRow parent, FieldInfo field, int index, string name, Type type, object value,
            bool usesUnityJson = false, object dictionaryKey = null, bool canWrite = true)
        {
            _parent = parent;
            _field = field;
            _index = index;
            _dictionaryKey = dictionaryKey;
            _type = type;
            _value = value;
            _usesUnityJson = parent?._usesUnityJson ?? usesUnityJson;
            _writable = canWrite && (parent?._writable ?? true) &&
                (field == null || !field.IsInitOnly && !field.IsNotSerialized);
            Name = name;
            Path = parent == null || parent.Path.Length == 0 ? name
                : index >= 0 || IsDictionaryEntry ? parent.Path + name : parent.Path + "." + name;
            Depth = parent == null ? -1 : parent.Depth + 1;

            var valueType = value?.GetType() ?? type;
            var unsupported = _usesUnityJson && (value is IDictionary || IsUnsupportedByUnityJson(type));
            var scalar = IsScalar(type);
            var displayValue = scalar || IsScalar(valueType) || IsReadOnlyValue(valueType);
            Editable = !unsupported && _writable && scalar;
            var cycle = value != null && IsAncestorReference(value, parent);
            var collection = value is IDictionary dictionary ? (ICollection)dictionary
                : value != null && GetElementType(value) != null ? (IList)value : null;
            CollectionCount = !unsupported && !displayValue && !cycle ? collection?.Count : null;
            CanExpand = !unsupported && !displayValue && !cycle && value != null && Depth < 64 &&
                (collection != null ? collection.Count > 0
                    : CanShowFields(valueType) && GetFields(valueType).Length > 0);
            _original = unsupported ? "(unsupported by JsonUtility)"
                : displayValue ? FormatValue(value)
                : cycle ? "(circular reference)"
                : value == null ? "(null)"
                : CollectionCount.HasValue || CanExpand ? string.Empty : "(read-only)";
            Text = _original;
        }

        public static SavenSaveDataRow CreateRoot(Type type, object model, bool usesUnityJson)
            => new SavenSaveDataRow(null, null, -1, string.Empty, type, model, usesUnityJson);

        public string Name { get; }
        public string Path { get; }
        public int Depth { get; }
        public string TypeName
        {
            get
            {
                if (_index < 0 || Editable)
                    return FormatType(_type);

                if (!CanExpand)
                    return FormatType(_value?.GetType() ?? _type);

                var runtimeType = _value?.GetType();
                return runtimeType == null || runtimeType == _type ? string.Empty : FormatType(runtimeType);
            }
        }
        public bool CanExpand { get; }
        public int? CollectionCount { get; }
        public bool Editable { get; }
        public bool IsEnum => _type.IsEnum;
        public bool IsBoolean => _type == typeof(bool);
        public TypeCode FieldTypeCode => Type.GetTypeCode(_type);

        public string[] GetEnumNames() => Enum.GetNames(_type);
        public string Text { get; set; }
        public bool Changed => Editable && Text != _original;

        public SavenSaveDataRow[] GetChildren()
        {
            if (_children != null)
                return _children;

            if (_value is IDictionary dictionary)
                return _children = _usesUnityJson ? Array.Empty<SavenSaveDataRow>() : GetDictionaryChildren(dictionary);

            var elementType = GetElementType(_value);
            if (elementType != null)
            {
                var list = (IList)_value;
                _children = new SavenSaveDataRow[list.Count];
                for (var index = 0; index < list.Count; index++)
                    _children[index] = new SavenSaveDataRow(this, null, index, $"[{index}]", elementType, list[index]);
            }
            else
            {
                var type = _parent == null ? _type : _value.GetType();
                _children = GetFields(type).OrderBy(field => field.Name, StringComparer.Ordinal)
                    .Select(field => new SavenSaveDataRow(this, field, -1, field.Name, field.FieldType, field.GetValue(_value)))
                    .ToArray();
            }
            return _children;
        }

        SavenSaveDataRow[] GetDictionaryChildren(IDictionary dictionary)
        {
            var dictionaryType = dictionary.GetType().GetInterfaces().FirstOrDefault(type =>
                type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IDictionary<,>));
            var valueType = dictionaryType?.GetGenericArguments()[1];
            var children = new List<SavenSaveDataRow>(dictionary.Count);
            var entries = new List<DictionaryEntry>(dictionary.Count);
            foreach (DictionaryEntry entry in dictionary)
                entries.Add(entry);

            var groups = entries.GroupBy(entry => FormatDictionaryKey(entry.Key), StringComparer.Ordinal);
            foreach (var group in groups)
            {
                // Keys with the same display text cannot safely identify an edit after the Viewer reloads.
                var distinguishable = group.Count() == 1;
                var index = 0;
                foreach (var entry in group)
                {
                    var name = distinguishable ? $"[{group.Key}]" : $"[{group.Key}, {++index}]";
                    var type = valueType ?? entry.Value?.GetType() ?? typeof(object);
                    children.Add(new SavenSaveDataRow(this, null, -1, name, type, entry.Value,
                        dictionaryKey: entry.Key, canWrite: distinguishable && !dictionary.IsReadOnly));
                }
            }
            return children.ToArray();
        }

        static string FormatDictionaryKey(object key)
        {
            var text = FormatValue(key).Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
            return $"\"{text}\"";
        }

        bool IsDictionaryEntry => _parent?._value is IDictionary;

        public object GetValue(object model)
        {
            if (_parent == null)
                return model;

            return ReadMember(_parent.GetValue(model));
        }

        public void SetValue(object model, object value)
        {
            var owner = _parent.GetValue(model);
            if (_field != null)
                _field.SetValue(owner, value);
            else if (IsDictionaryEntry)
                GetDictionaryWithKey(owner)[_dictionaryKey] = value;
            else
                ((IList)owner)[_index] = value;

            // Writing to a struct mutates a boxed copy. Put that copy back into its owner.
            if (owner.GetType().IsValueType)
                _parent.SetValue(model, owner);
        }

        object ReadMember(object owner)
        {
            if (IsDictionaryEntry)
                return GetDictionaryWithKey(owner)[_dictionaryKey];

            if (owner == null || (owner is IList list && _index >= list.Count))
                throw new InvalidOperationException($"{Path} is missing from the saved data.");
            return _field != null ? _field.GetValue(owner) : ((IList)owner)[_index];
        }

        IDictionary GetDictionaryWithKey(object owner)
        {
            if (owner is IDictionary dictionary && dictionary.Contains(_dictionaryKey))
                return dictionary;

            throw new InvalidOperationException($"{Path} is missing from the saved data.");
        }

        public static string FormatValue(object value)
        {
            return value switch
            {
                float number => number.ToString("R", CultureInfo.InvariantCulture),
                double number => number.ToString("R", CultureInfo.InvariantCulture),
                Guid guid => guid.ToString("D"),
                DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
                DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
                TimeSpan duration => duration.ToString("c", CultureInfo.InvariantCulture),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            };
        }

        public object Parse()
        {
            try
            {
                return _type.IsEnum
                    ? Enum.Parse(_type, Text, ignoreCase: true)
                    : Convert.ChangeType(Text, _type, CultureInfo.InvariantCulture);
            }
            catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
            {
                throw new FormatException($"Enter a valid {TypeName} for {Path}.", error);
            }
        }

        static bool IsScalar(Type type)
        {
            var code = Type.GetTypeCode(type);
            return type.IsEnum || code is TypeCode.String or TypeCode.Boolean
                or >= TypeCode.SByte and <= TypeCode.Decimal;
        }

        static bool IsReadOnlyValue(Type type)
            => type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset) ||
            type == typeof(TimeSpan) || type == typeof(char);

        static bool IsUnsupportedByUnityJson(Type type)
        {
            if (type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset) ||
                type == typeof(TimeSpan) || type == typeof(decimal) || Nullable.GetUnderlyingType(type) != null ||
                typeof(IDictionary).IsAssignableFrom(type))
                return true;

            if (type.IsArray)
                return type.GetArrayRank() != 1 || IsUnsupportedUnityJsonElement(type.GetElementType());

            return IsList(type) && IsUnsupportedUnityJsonElement(type.GetGenericArguments()[0]);
        }

        static bool IsUnsupportedUnityJsonElement(Type type)
            => type.IsArray || IsList(type) || IsUnsupportedByUnityJson(type);

        static bool IsList(Type type)
            => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);

        static Type GetElementType(object value)
        {
            if (value is Array array)
                return array.Rank == 1 && array.GetLowerBound(0) == 0 ? array.GetType().GetElementType() : null;

            var type = value.GetType();
            return IsList(type) ? type.GetGenericArguments()[0] : null;
        }

        static bool CanShowFields(Type type)
            => !type.IsArray && !typeof(IEnumerable).IsAssignableFrom(type) &&
            !typeof(UnityEngine.Object).IsAssignableFrom(type) && !IsScalar(type);

        static FieldInfo[] GetFields(Type type) => type.GetFields(BindingFlags.Instance | BindingFlags.Public);

        static bool IsAncestorReference(object value, SavenSaveDataRow parent)
        {
            for (var item = parent; item != null; item = item._parent)
            {
                if (ReferenceEquals(value, item._value))
                    return true;
            }
            return false;
        }

        static string FormatType(Type type)
        {
            if (type.IsArray)
                return $"{FormatType(type.GetElementType())}[{new string(',', type.GetArrayRank() - 1)}]";

            var nullableType = Nullable.GetUnderlyingType(type);
            if (nullableType != null)
                return FormatType(nullableType) + "?";

            if (type.IsGenericType)
            {
                var name = type.Name;
                return $"{name.Substring(0, name.IndexOf('`'))}<{string.Join(", ", type.GetGenericArguments().Select(FormatType))}>";
            }

            if (type.IsEnum)
                return type.Name;

            return Type.GetTypeCode(type) switch
            {
                TypeCode.String => "string",
                TypeCode.Boolean => "bool",
                TypeCode.Char => "char",
                TypeCode.SByte => "sbyte",
                TypeCode.Byte => "byte",
                TypeCode.Int16 => "short",
                TypeCode.UInt16 => "ushort",
                TypeCode.Int32 => "int",
                TypeCode.UInt32 => "uint",
                TypeCode.Int64 => "long",
                TypeCode.UInt64 => "ulong",
                TypeCode.Single => "float",
                TypeCode.Double => "double",
                TypeCode.Decimal => "decimal",
                _ => type == typeof(object) ? "object" : type.Name
            };
        }
    }
}
