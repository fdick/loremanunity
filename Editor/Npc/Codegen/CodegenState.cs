using System;
using System.Collections.Generic;

namespace Loreman.Dialogues.Editor
{
    // The memory of the code generator: Generated/codegen.json. It pins the C# names to the ids of the declarations, so renaming something in Loreman does not rename a class that
    // the game's code already uses, and it keeps what a deleted declaration looked like while a class of the game still stands on it. Commit it with the rest of the code.
    // The fields are public and plain so that JsonUtility reads and writes them.

    [Serializable]
    public sealed class CodegenParam
    {
        /// <summary>The id of the parameter in Loreman.</summary>
        public string id;

        /// <summary>Its name in Loreman when the code was last made.</summary>
        public string name;

        /// <summary>The name of the property (or argument) in C#, pinned.</summary>
        public string member;

        /// <summary>A <see cref="Loreman.Npc.NpcValueType"/>.</summary>
        public int type;
    }

    [Serializable]
    public sealed class CodegenOutcome
    {
        public string id;
        public string name;
        public string member;
    }

    [Serializable]
    public sealed class CodegenAction
    {
        public string id;

        /// <summary>The name in Loreman when the code was last made.</summary>
        public string name;

        /// <summary>The pinned start of the names of the classes: <c>Sleep</c> gives <c>SleepActionBase</c> and <c>SleepAction</c>.</summary>
        public string stem;

        public long signature;

        /// <summary>See <see cref="Loreman.Npc.NpcShape"/>.</summary>
        public string shape;

        /// <summary>The declaration is gone from Loreman; its base class stays, marked obsolete, while a class of the game stands on it.</summary>
        public bool obsolete;

        /// <summary>The code of the class made for the game once (empty: it was not made by the generator). It tells a class nobody changed from one somebody did.</summary>
        public string stub;

        public List<CodegenParam> parameters = new List<CodegenParam>();
        public List<CodegenOutcome> outcomes = new List<CodegenOutcome>();
    }

    [Serializable]
    public sealed class CodegenQuery
    {
        public string id;
        public string name;
        public string stem;
        public long signature;
        public string shape;
        public bool obsolete;
        public string stub;

        /// <summary>The type of the answer.</summary>
        public int result;

        public List<CodegenParam> parameters = new List<CodegenParam>();
    }

    [Serializable]
    public sealed class CodegenEvent
    {
        public string id;
        public string name;

        /// <summary><c>PlayerTalks</c> gives the struct <c>PlayerTalksEvent</c>.</summary>
        public string stem;

        public long signature;
        public List<CodegenParam> fields = new List<CodegenParam>();
    }

    [Serializable]
    public sealed class CodegenMarker
    {
        public string id;
        public string name;
        public string member;
    }

    [Serializable]
    public sealed class CodegenVariable
    {
        /// <summary>The stable key of the variable (<see cref="Loreman.Npc.BrainVariable.Key"/>), in digits.</summary>
        public string key;

        /// <summary>"param" (a parameter of a brain), "npc" (the memory of an NPC) or "shared" (of the world).</summary>
        public string scope;

        public string name;
        public string member;
        public int type;
    }

    [Serializable]
    public sealed class CodegenFile
    {
        public const int CurrentVersion = 1;

        public int version = CurrentVersion;

        /// <summary>The Loreman project the code is made from.</summary>
        public string projectId;

        public string projectName;
        public List<CodegenAction> actions = new List<CodegenAction>();
        public List<CodegenQuery> queries = new List<CodegenQuery>();
        public List<CodegenEvent> events = new List<CodegenEvent>();
        public List<CodegenMarker> markers = new List<CodegenMarker>();
        public List<CodegenVariable> variables = new List<CodegenVariable>();

        /// <summary>A copy to work on (the one given is left as it is).</summary>
        public CodegenFile Clone()
        {
            var copy = new CodegenFile { version = version, projectId = projectId, projectName = projectName };
            foreach (var a in actions)
            {
                var c = new CodegenAction { id = a.id, name = a.name, stem = a.stem, signature = a.signature, shape = a.shape, obsolete = a.obsolete, stub = a.stub };
                foreach (var p in a.parameters) c.parameters.Add(new CodegenParam { id = p.id, name = p.name, member = p.member, type = p.type });
                foreach (var o in a.outcomes) c.outcomes.Add(new CodegenOutcome { id = o.id, name = o.name, member = o.member });
                copy.actions.Add(c);
            }
            foreach (var q in queries)
            {
                var c = new CodegenQuery { id = q.id, name = q.name, stem = q.stem, signature = q.signature, shape = q.shape, obsolete = q.obsolete, stub = q.stub, result = q.result };
                foreach (var p in q.parameters) c.parameters.Add(new CodegenParam { id = p.id, name = p.name, member = p.member, type = p.type });
                copy.queries.Add(c);
            }
            foreach (var e in events)
            {
                var c = new CodegenEvent { id = e.id, name = e.name, stem = e.stem, signature = e.signature };
                foreach (var p in e.fields) c.fields.Add(new CodegenParam { id = p.id, name = p.name, member = p.member, type = p.type });
                copy.events.Add(c);
            }
            foreach (var m in markers) copy.markers.Add(new CodegenMarker { id = m.id, name = m.name, member = m.member });
            foreach (var v in variables) copy.variables.Add(new CodegenVariable { key = v.key, scope = v.scope, name = v.name, member = v.member, type = v.type });
            return copy;
        }
    }
}
