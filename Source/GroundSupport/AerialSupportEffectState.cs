using System;
using System.Collections.Generic;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>按配置索引隔离效果状态；旧静态 ref 接口也使用同一份可存档状态。</summary>
    public sealed class AerialSupportEffectState : IExposable
    {
        public int effectIndex;
        public string propertiesType = "";
        public Dictionary<string, object> values = new Dictionary<string, object>();
        private List<StateValue>? savedValues;
        [Unsaved(false)] public object[]? arguments;

        public void ExposeData()
        {
            Scribe_Values.Look(ref effectIndex, "effectIndex");
            Scribe_Values.Look(ref propertiesType, "propertiesType", "");
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                savedValues = new List<StateValue>();
                foreach (var pair in values) savedValues.Add(new StateValue(pair.Key, pair.Value));
            }
            Scribe_Collections.Look(ref savedValues, "values", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                values = new Dictionary<string, object>();
                if (savedValues != null)
                    foreach (var entry in savedValues)
                        if (entry?.Value != null) values[entry.name] = entry.Value;
            }
        }

        private sealed class StateValue : IExposable
        {
            public string name = "";
            private string kind = "";
            private int intValue;
            private float floatValue;
            private bool boolValue;
            private string? stringValue;
            private List<IntVec3>? cells;
            private HashSet<int>? indices;
            private IExposable? deepValue;

            public StateValue() { }
            public StateValue(string name, object value)
            {
                this.name = name;
                switch (value)
                {
                    case int n: kind = "int"; intValue = n; break;
                    case float n: kind = "float"; floatValue = n; break;
                    case bool b: kind = "bool"; boolValue = b; break;
                    case string s: kind = "string"; stringValue = s; break;
                    case List<IntVec3> list: kind = "cells"; cells = list; break;
                    case HashSet<int> set: kind = "indices"; indices = set; break;
                    case IExposable deep: kind = "deep"; deepValue = deep; break;
                    default: throw new InvalidOperationException("Unsupported aerial effect state: " + value.GetType());
                }
            }

            public object? Value
            {
                get
                {
                    switch (kind)
                    {
                        case "int": return intValue;
                        case "float": return floatValue;
                        case "bool": return boolValue;
                        case "string": return stringValue;
                        case "cells": return cells;
                        case "indices": return indices;
                        case "deep": return deepValue;
                        default: return null;
                    }
                }
            }

            public void ExposeData()
            {
                Scribe_Values.Look(ref name, "name", "");
                Scribe_Values.Look(ref kind, "kind", "");
                switch (kind)
                {
                    case "int": Scribe_Values.Look(ref intValue, "value"); break;
                    case "float": Scribe_Values.Look(ref floatValue, "value"); break;
                    case "bool": Scribe_Values.Look(ref boolValue, "value"); break;
                    case "string": Scribe_Values.Look(ref stringValue, "value"); break;
                    case "cells": Scribe_Collections.Look(ref cells, "value", LookMode.Value); break;
                    case "indices": Scribe_Collections.Look(ref indices, "value", LookMode.Value); break;
                    case "deep": Scribe_Deep.Look(ref deepValue, "value"); break;
                }
            }
        }
    }
}
