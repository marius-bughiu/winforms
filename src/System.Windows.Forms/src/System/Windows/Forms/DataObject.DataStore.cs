// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Runtime.Serialization;

namespace System.Windows.Forms;

public partial class DataObject
{
    private class DataStore : IDataObject
    {
        private class DataStoreEntry
        {
            public object? Data { get; }
            public bool AutoConvert { get; }

            public DataStoreEntry(object? data, bool autoConvert)
            {
                Data = data;
                AutoConvert = autoConvert;
            }
        }

        private readonly Dictionary<string, DataStoreEntry> _data = new(BackCompatibleStringComparer.Default);

        // Protect dictionary state only. Validation, conversion and other callouts run outside this gate.
        private readonly object _syncRoot = new();

        public DataStore()
        {
            CompModSwitches.DataObject.TraceVerbose("DataStore: Constructed DataStore");
        }

        public virtual object? GetData(string format, bool autoConvert)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: GetData: {format}, {autoConvert}");
            if (string.IsNullOrWhiteSpace(format))
            {
                return null;
            }

            object? baseVar = null;
            if (TryGetEntry(format, out DataStoreEntry? dse))
            {
                baseVar = dse.Data;
            }

            object? original = baseVar;

            if (autoConvert
                && (dse is null || dse.AutoConvert)
                && (baseVar is null || baseVar is MemoryStream))
            {
                string[]? mappedFormats = GetMappedFormats(format);
                if (mappedFormats is not null)
                {
                    for (int i = 0; i < mappedFormats.Length; i++)
                    {
                        if (!format.Equals(mappedFormats[i]))
                        {
                            if (TryGetEntry(mappedFormats[i], out DataStoreEntry? found))
                            {
                                baseVar = found.Data;
                            }

                            if (baseVar is not null && baseVar is not MemoryStream)
                            {
                                original = null;
                                break;
                            }
                        }
                    }
                }
            }

            if (original is not null)
            {
                return original;
            }
            else
            {
                return baseVar;
            }
        }

        private bool TryGetEntry(string format, [NotNullWhen(true)] out DataStoreEntry? entry)
        {
            lock (_syncRoot)
            {
                return _data.TryGetValue(format, out entry);
            }
        }

        public virtual object? GetData(string format)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: GetData: {format}");
            return GetData(format, true);
        }

        public virtual object? GetData(Type format)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: GetData: {format.FullName}");
            return GetData(format.FullName!);
        }

        public virtual void SetData(string format, bool autoConvert, object? data)
        {
            DataStoreEntry entry = CreateEntry(ref format, autoConvert, data);
            lock (_syncRoot)
            {
                _data[format] = entry;
            }
        }

        private static DataStoreEntry CreateEntry(ref string format, bool autoConvert, object? data)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: SetData: {format}, {autoConvert}, {data?.ToString() ?? "(null)"}");
            if (string.IsNullOrWhiteSpace(format))
            {
                ArgumentNullException.ThrowIfNull(format);

                throw new ArgumentException(SR.DataObjectWhitespaceEmptyFormatNotAllowed, nameof(format));
            }

            // We do not have proper support for Dibs, so if the user explicitly asked
            // for Dib and provided a Bitmap object we can't convert.  Instead, publish as an HBITMAP
            // and let the system provide the conversion for us.
            if (data is Bitmap && format.Equals(DataFormats.Dib))
            {
                if (autoConvert)
                {
                    format = DataFormats.Bitmap;
                }
                else
                {
                    throw new NotSupportedException(SR.DataObjectDibNotSupported);
                }
            }

            return new DataStoreEntry(data, autoConvert);
        }

        public virtual void SetData(string format, object? data)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: SetData: {format}, {data?.ToString() ?? "(null)"}");
            SetData(format, true, data);
        }

        public virtual void SetData(Type format, object? data)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: SetData: {format?.FullName ?? "(null)"}, {data?.ToString() ?? "(null)"}");
            ArgumentNullException.ThrowIfNull(format);

            SetData(format.FullName!, data);
        }

        public virtual void SetData(object? data)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: SetData: {data?.ToString() ?? "(null)"}");
            ArgumentNullException.ThrowIfNull(data);

            if (data is ISerializable && !GetDataPresent(DataFormats.Serializable, autoConvert: false))
            {
                string format = DataFormats.Serializable;
                DataStoreEntry entry = CreateEntry(ref format, autoConvert: true, data);
                lock (_syncRoot)
                {
                    // Validation and tracing can reenter this store before the first entry is published.
                    if (!_data.ContainsKey(DataFormats.Serializable))
                    {
                        _data[format] = entry;
                    }
                }
            }

            SetData(data.GetType(), data);
        }

        public virtual bool GetDataPresent(Type format)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: GetDataPresent: {format.FullName}");
            return GetDataPresent(format.FullName!);
        }

        public virtual bool GetDataPresent(string format, bool autoConvert)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: GetDataPresent: {format}, {autoConvert}");
            if (string.IsNullOrWhiteSpace(format))
            {
                return false;
            }

            if (!autoConvert)
            {
                lock (_syncRoot)
                {
                    return _data.ContainsKey(format);
                }
            }
            else
            {
                string[] formats = GetFormats(autoConvert);
                CompModSwitches.DataObject.TraceVerbose($"DataStore:  got {formats.Length} formats from get formats");
                Debug.Assert(formats is not null, "Null returned from GetFormats");
                for (int i = 0; i < formats.Length; i++)
                {
                    Debug.Assert(formats[i] is not null, $"Null format inside of formats at index {i}");
                    if (format.Equals(formats[i]))
                    {
                        CompModSwitches.DataObject.TraceVerbose("DataStore: GetDataPresent: returning true");
                        return true;
                    }
                }

                CompModSwitches.DataObject.TraceVerbose("DataStore: GetDataPresent: returning false");
                return false;
            }
        }

        public virtual bool GetDataPresent(string format)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: GetDataPresent: {format}");
            return GetDataPresent(format, true);
        }

        public virtual string[] GetFormats(bool autoConvert)
        {
            CompModSwitches.DataObject.TraceVerbose($"DataStore: GetFormats: {autoConvert}");
            KeyValuePair<string, DataStoreEntry>[] entries;
            lock (_syncRoot)
            {
                if (!autoConvert)
                {
                    string[] definedFormats = new string[_data.Count];
                    _data.Keys.CopyTo(definedFormats, 0);
                    return definedFormats;
                }

                entries = new KeyValuePair<string, DataStoreEntry>[_data.Count];
                ((ICollection<KeyValuePair<string, DataStoreEntry>>)_data).CopyTo(entries, 0);
            }

            // Since we are only adding elements to the HashSet, the order will be preserved.
            HashSet<string> distinctFormats = new(entries.Length);
            foreach (KeyValuePair<string, DataStoreEntry> entry in entries)
            {
                if (entry.Value.AutoConvert)
                {
                    foreach (string format in GetMappedFormats(entry.Key)!)
                    {
                        distinctFormats.Add(format);
                    }
                }
                else
                {
                    distinctFormats.Add(entry.Key);
                }
            }

            return distinctFormats.ToArray();
        }

        public virtual string[] GetFormats()
        {
            CompModSwitches.DataObject.TraceVerbose("DataStore: GetFormats");
            return GetFormats(true);
        }
    }
}
