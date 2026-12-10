using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SW2URDF.URDF;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SW2URDF.URDFExport
{
    public sealed partial class ExportPropertyManager
    {
        private const int CollisionSelectionID = 32;
        private const int CollisionOrderID = 33;
        private const int CollisionRemoveID = 34;
        private const int CollisionClearID = 35;
        private PropertyManagerPageSelectionbox collisionSelection;
        private PropertyManagerPageListbox collisionOrder;
        private bool fillingSelections;

        private void SetupCollisionSelection()
        {
            int options = (int)swAddControlOptions_e.swControlOptions_Visible |
                (int)swAddControlOptions_e.swControlOptions_Enabled;
            collisionSelection = (PropertyManagerPageSelectionbox)PMGroup.AddControl2(CollisionSelectionID,
                (short)swPropertyManagerPageControlType_e.swControlType_Selectionbox,
                "Additional collision models", 0, options,
                "Select component instances or bodies. One STL per item; URDF is unchanged.");
            PMSelection.Mark = 1;
            collisionSelection.Mark = 2;
            collisionSelection.AllowSelectInMultipleBoxes = true;
            collisionSelection.AllowMultipleSelectOfSameEntity = false;
            collisionSelection.SingleEntityOnly = false;
            collisionSelection.Height = 50;
            collisionSelection.SetSelectionFilters(new int[] { (int)swSelectType_e.swSelCOMPONENTS,
                (int)swSelectType_e.swSelSOLIDBODIES, (int)swSelectType_e.swSelSURFACEBODIES });
            collisionOrder = (PropertyManagerPageListbox)PMGroup.AddControl2(CollisionOrderID,
                (short)swPropertyManagerPageControlType_e.swControlType_Listbox,
                "Collision STL order (including missing selections)", 0, options,
                "List position is the filename index. Missing items keep their index until removed.");
            collisionOrder.Height = 55;
            PMGroup.AddControl2(CollisionRemoveID, (short)swPropertyManagerPageControlType_e.swControlType_Button,
                "Remove selected collision model", 0, options, "Remove the highlighted item from the ordered list");
            PMGroup.AddControl2(CollisionClearID, (short)swPropertyManagerPageControlType_e.swControlType_Button,
                "Clear collision models", 0, options, "Remove all additional collision models for this link");
        }

        private void SaveCollisionSelection()
        {
            if (fillingSelections || previouslySelectedNode == null || collisionSelection == null) return;
            Link link = previouslySelectedNode.Link;
            var selected = new List<CollisionModel>();
            SelectionMgr manager = ActiveSWModel.SelectionManager;
            for (int i = 1; i <= manager.GetSelectedObjectCount2(collisionSelection.Mark); i++)
            {
                object entity = manager.GetSelectedObject6(i, collisionSelection.Mark);
                Component2 owner = manager.GetSelectedObjectsComponent4(i, collisionSelection.Mark) as Component2;
                var item = CollisionModel.Capture(ActiveSWModel, entity, owner);
                if (!selected.Any(other => other.SameSelection(item))) selected.Add(item);
            }
            var updated = new List<CollisionModel>();
            foreach (CollisionModel existing in link.CollisionModels)
            {
                CollisionModel match = selected.FirstOrDefault(item => existing.SameSelection(item));
                if (match != null)
                {
                    updated.Add(match);
                    selected.Remove(match);
                }
                else if (!existing.IsResolved) updated.Add(existing);
            }
            updated.AddRange(selected);
            link.CollisionModels = updated;
            FillCollisionOrder(link);
        }

        private void FillCollisionOrder(Link link)
        {
            collisionOrder.Clear();
            if (link.CollisionModels.Count > 0)
                collisionOrder.AddItems(link.CollisionModels.Select((item, i) => (i + 1) + ": " + item.DisplayName +
                    (item.IsResolved ? "" : " [unavailable: " + item.LoadError + "]")).ToArray());
        }

        private void FillSelections(Link link)
        {
            fillingSelections = true;
            try
            {
                CommonSwOperations.SelectComponents(ActiveSWModel, link.SWComponents, true, PMSelection.Mark);
                SelectionMgr manager = ActiveSWModel.SelectionManager;
                SelectData data = manager.CreateSelectData();
                data.Mark = collisionSelection.Mark;
                foreach (CollisionModel item in link.CollisionModels)
                {
                    item.Resolve(ActiveSWModel);
                    if (!item.IsResolved) continue;
                    bool selected = item.IsBody ? item.Body.Select2(true, data) : item.Component.Select4(true, data, false);
                    if (!selected) item.LoadError = "Could not restore the selection.";
                }
                FillCollisionOrder(link);
            }
            finally { fillingSelections = false; }
        }

        private void RemoveCollisionSelection(bool clear)
        {
            int index = collisionOrder.CurrentSelection;
            SaveActiveNode();
            if (previouslySelectedNode == null) return;
            Link link = previouslySelectedNode.Link;
            if (clear) link.CollisionModels.Clear();
            else if (index >= 0 && index < link.CollisionModels.Count) link.CollisionModels.RemoveAt(index);
            FillSelections(link);
            collisionSelection.SetSelectionFocus();
        }
    }
}
