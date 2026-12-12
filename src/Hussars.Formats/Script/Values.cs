using System;
using System.Collections.Generic;

namespace Hussars.Formats.Script
{
    // Script values are plain CLR objects: long (all integers), double, bool, string, null (nil),
    // RecordValue and ArrayValue.

    /// <summary>Somewhere a value can be stored: a variable, a record field, an array element.</summary>
    public abstract class Location
    {
        public abstract object? Get();
        public abstract void Set(object? value);
    }

    /// <summary>A variable. <see cref="Type"/> drives conversions and copying on assignment.</summary>
    public sealed class Slot : Location
    {
        public Slot(TypeRef? type, object? value) { Type = type; Value = value; }
        public TypeRef? Type { get; }
        public object? Value;
        public Location? Alias; // set for var parameters: reads and writes go to the caller's storage

        public override object? Get() => Alias != null ? Alias.Get() : Value;

        public override void Set(object? value)
        {
            if (Alias != null) Alias.Set(value);
            else Value = value;
        }
    }

    /// <summary>An instance of a class or record. Assignment copies it (see Interpreter.Store).</summary>
    public sealed class RecordValue
    {
        internal RecordValue(RecordDecl decl, object?[] values) { Decl = decl; Values = values; }
        public RecordDecl Decl { get; }
        internal object?[] Values { get; }
        internal TypeRef[] Types = Array.Empty<TypeRef>();
        internal Interpreter? Owner;

        public bool HasField(string name) => Decl.FieldIndex!.ContainsKey(name);

        /// <summary>Reads a field by (lower-case) name.</summary>
        public object? this[string name]
        {
            get
            {
                var i = Decl.FieldIndex![name];
                return Values[i] ??= Owner!.Materialize(Types[i], Values[i]);
            }
        }

        internal RecordValue Clone()
        {
            var copy = new object?[Values.Length];
            for (var i = 0; i < copy.Length; i++) copy[i] = Interpreter.CopyIfAggregate(Types[i], Values[i]);
            return new RecordValue(Decl, copy) { Types = Types, Owner = Owner };
        }

        public override string ToString() => Decl.Name;
    }

    /// <summary>array [Lo..Hi] of T. Elements are created on first access, so huge global grids cost nothing.</summary>
    public sealed class ArrayValue
    {
        internal ArrayValue(long lo, long hi, TypeRef element, Interpreter owner)
        {
            Lo = lo;
            Hi = hi;
            Element = element;
            _owner = owner;
        }

        private readonly Interpreter _owner;
        private object?[]? _items;
        public long Lo { get; }
        public long Hi { get; }
        public TypeRef Element { get; }
        public long Length => Hi - Lo + 1;

        private int Offset(long index)
        {
            if (index < Lo || index > Hi) throw new ScriptException($"array index {index} out of range [{Lo}..{Hi}]");
            _items ??= new object?[Length];
            return (int)(index - Lo);
        }

        public object? this[long index]
        {
            get
            {
                var i = Offset(index);
                return _items![i] ??= _owner.Materialize(Element, null);
            }
            set
            {
                var i = Offset(index); // allocates _items
                _items![i] = value;
            }
        }

        internal ArrayValue Clone()
        {
            var copy = new ArrayValue(Lo, Hi, Element, _owner);
            if (_items != null)
            {
                copy._items = new object?[_items.Length];
                for (var i = 0; i < _items.Length; i++) copy._items[i] = Interpreter.CopyIfAggregate(Element, _items[i]);
            }
            return copy;
        }

        public IEnumerable<object?> Items()
        {
            for (var i = Lo; i <= Hi; i++) yield return this[i];
        }
    }

    /// <summary>
    /// Stands in for the scripts' TIntegerList/TPtrList, which manage raw memory the interpreter doesn't model.
    /// Same method names (Add, Get, Set, GetCount, Clear, Delete, Remove, IndexOf, ...), 0-based.
    /// </summary>
    public sealed class NativeList
    {
        internal NativeList(string typeName) { TypeName = typeName; }
        public string TypeName { get; }
        public List<object?> Items { get; } = new List<object?>();

        internal NativeList Clone()
        {
            var copy = new NativeList(TypeName);
            copy.Items.AddRange(Items);
            return copy;
        }
    }

    internal sealed class FieldLocation : Location
    {
        private readonly RecordValue _rec;
        private readonly int _index;
        public FieldLocation(RecordValue rec, int index) { _rec = rec; _index = index; }
        public TypeRef Type => _rec.Types[_index];
        public override object? Get() => _rec.Values[_index] ??= _rec.Owner!.Materialize(Type, null);
        public override void Set(object? value) => _rec.Values[_index] = value;
    }

    internal sealed class ElementLocation : Location
    {
        private readonly ArrayValue _array;
        private readonly long _index;
        public ElementLocation(ArrayValue array, long index) { _array = array; _index = index; }
        public TypeRef Type => _array.Element;
        public override object? Get() => _array[_index];
        public override void Set(object? value) => _array[_index] = value;
    }

    /// <summary>A routine together with the scope it was declared in (nested routines see their parent's locals).</summary>
    internal sealed class Closure
    {
        public Closure(Routine routine, Scope? parent) { Routine = routine; Parent = parent; }
        public Routine Routine { get; }
        public Scope? Parent { get; }
    }

    internal sealed class Scope
    {
        public Scope(Scope? parent, RecordValue? self = null) { Parent = parent; Self = self; }
        public Scope? Parent { get; }
        /// <summary>The instance a method runs on; its fields and methods are visible as plain names.</summary>
        public RecordValue? Self { get; }
        public Dictionary<string, object>? Names; // Slot, Closure, RecordDecl, TypeRef (alias) or ConstValue

        public void Define(string name, object binding) => (Names ??= new Dictionary<string, object>())[name] = binding;
    }

    internal sealed class ConstValue
    {
        public ConstValue(object? value) { Value = value; }
        public object? Value { get; }
    }
}
