using SolidWorks.Interop.sldworks;
using System;
using System.Linq;
using System.Runtime.Serialization;

namespace SW2URDF.URDF
{
    // References are saved in the top-level assembly context so repeated part instances stay distinct.
    [DataContract]
    public class CollisionModel
    {
        [DataMember] public bool IsBody;
        [DataMember] public byte[] Reference;
        [DataMember] public byte[] OwnerReference;
        [DataMember] public string DisplayName;

        public Component2 Component;
        public Body2 Body;
        public string LoadError;
        public bool IsResolved => string.IsNullOrEmpty(LoadError) && (IsBody ? Body != null : Component != null);

        public static CollisionModel Capture(ModelDoc2 assembly, object selected, Component2 owner)
        {
            if (!(selected is Component2) && !(selected is Body2))
                throw new ArgumentException("Select a component instance or a CAD body.");
            var item = new CollisionModel
            {
                IsBody = selected is Body2,
                Reference = (byte[])assembly.Extension.GetPersistReference3(selected),
                Component = selected as Component2 ?? owner,
                Body = selected as Body2
            };
            if (item.IsBody && owner == null)
                throw new InvalidOperationException("The selected body has no owning component instance.");
            if (item.Reference == null || item.Reference.Length == 0)
                throw new InvalidOperationException("SolidWorks could not create a persistent reference for the selection.");
            item.OwnerReference = item.IsBody ? (byte[])assembly.Extension.GetPersistReference3(owner) : null;
            item.DisplayName = item.IsBody ? owner.Name2 + "/" + item.Body.Name : item.Component.Name2;
            return item;
        }

        public void Resolve(ModelDoc2 assembly)
        {
            Component = null;
            Body = null;
            LoadError = null;
            try
            {
                if (Reference == null || Reference.Length == 0) throw new InvalidOperationException("Missing persistent reference.");
                object selected = assembly.Extension.GetObjectByPersistReference3(Reference, out int error);
                if (error != 0 || selected == null) throw new InvalidOperationException("Selection is unavailable (reference state " + error + ").");
                if (IsBody)
                {
                    Body = selected as Body2;
                    Component = assembly.Extension.GetObjectByPersistReference3(OwnerReference, out error) as Component2;
                    if (Body == null || Component == null || error != 0) throw new InvalidOperationException("Body or owning instance is unavailable.");
                }
                else Component = selected as Component2;
                if (Component == null || Component.IsSuppressed()) throw new InvalidOperationException("Component is missing or suppressed.");
            }
            catch (Exception e) { LoadError = e.Message; }
        }

        public bool SameSelection(CollisionModel other)
        {
            return IsBody == other.IsBody && Reference != null && other.Reference != null &&
                Reference.SequenceEqual(other.Reference) &&
                (OwnerReference ?? Array.Empty<byte>()).SequenceEqual(other.OwnerReference ?? Array.Empty<byte>());
        }

        public CollisionModel Clone()
        {
            var copy = (CollisionModel)MemberwiseClone();
            copy.Reference = Reference == null ? null : (byte[])Reference.Clone();
            copy.OwnerReference = OwnerReference == null ? null : (byte[])OwnerReference.Clone();
            return copy;
        }
    }
}
