using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Services;

namespace AmpUp.Views;

/// <summary>
/// Ready-made Spaces from <see cref="SpaceTemplates"/>, offered in the "New Space" list.
/// Adding one copies it into the N3 config under a unique name and opens it.
/// </summary>
public partial class ButtonsView
{
    private void AddTemplateToSpaces(SpaceTemplates.Template tmpl)
    {
        if (_config == null) return;

        var folder = tmpl.Build();
        // A knob that turns pages or Spaces may be the only way out, so it keeps doing that here
        foreach (var context in folder.EncoderContexts)
            context.Knobs.RemoveAll(k => _config.N3.Knobs.Any(own => own.Idx == k.Idx && own.Target is "sc_page_cycle" or "sc_space_cycle"));
        // Unique name on collision, same pattern as CreateV2Space.
        if (_config.N3.Folders.Any(f => f.Name == folder.Name))
        {
            int counter = 2;
            string candidate;
            do { candidate = $"{folder.Name} ({counter++})"; }
            while (_config.N3.Folders.Any(f => f.Name == candidate));
            folder.Name = candidate;
        }
        _config.N3.Folders.Add(folder);
        QueueSave();

        // Drop the user straight into the new Space so they see their add
        // reflected on the device chassis.
        NavigateToFolderInEditor(folder.Name);
    }
}
