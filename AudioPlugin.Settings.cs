using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Audio;

/// <summary>The plugin's settings page (<see cref="IPluginSettingsPage"/>).</summary>
public sealed partial class AudioPlugin
{
    public IReadOnlyList<PluginSettingDescriptor> SettingsSchema => BuildSchema();

    public void OnSettingsSaved()
    {
        _aliasStore?.CleanupEmpty();
        _aliasStore?.Reload();
        _barColors?.CleanupEmpty();
        // Collapse the per-device playback toggles back into a single selection.
        if (_audio.IsSupported)
            _playbackDevices?.Normalize(Endpoints(AudioEndpointKind.Render));
        // An alias may have changed, which the current-output label caches for its poll interval.
        AudioCurrentOutputCommand.InvalidateLabel();
        // Also repaints the live volume strips, in case the layout toggle flipped.
        RefreshDeviceButtons();
    }

    private IReadOnlyList<PluginSettingDescriptor> BuildSchema()
    {
        if (!_audio.IsSupported || _aliasStore == null) return [];

        var outputs = Endpoints(AudioEndpointKind.Render);
        var inputs = Endpoints(AudioEndpointKind.Capture);

        var list = new List<PluginSettingDescriptor>
        {
            new()
            {
                Key = "__heading_volume",
                Label = "Volume Control",
                Kind = PluginSettingKind.Heading,
                DefaultValue = string.Empty
            },
            new()
            {
                Key = VolumeStep.SettingKey,
                Label = "Step size (%)",
                Kind = PluginSettingKind.Number,
                Description = "Volume change per dial step or button press, for every command without a step "
                              + "size of its own. 0: 2 % for devices, 5 % for applications and the mixer.",
                // Not the built-in step: the host writes every field on save, which would pin the
                // applications to the devices' step.
                DefaultValue = 0L
            },
            new()
            {
                Key = "__heading_strip",
                Label = "Side-Strip Volume Bars",
                Kind = PluginSettingKind.Heading,
                Description = "How the volume bars are arranged on the side strip.",
                DefaultValue = string.Empty
            },
            new()
            {
                Key = AudioVolumeStripProvider.HorizontalLayoutKey,
                Label = "Horizontal segments",
                Kind = PluginSettingKind.Toggle,
                Description = "Off: side-by-side vertical bars. On: 3 stacked horizontal segments.",
                DefaultValue = false
            },
            new()
            {
                Key = AudioVolumeStripProvider.MirrorRightKey,
                Label = "Mirror right strip",
                Kind = PluginSettingKind.Toggle,
                Description = "On: the right strip's bars run from the outer edge inward, so the top "
                              + "dials on both sides drive the outermost bars. Vertical bars only.",
                DefaultValue = false
            },
            new()
            {
                Key = AudioBarColorStore.DefaultKey,
                Label = "Bar color",
                Kind = AudioBarColorStore.ColorKind,
                Description = "Hex color such as #4CAF50. Used by every bar without a color of "
                              + "its own, app dials included. Empty: green.",
                DefaultValue = string.Empty
            },
            new()
            {
                Key = "__heading_outputs",
                Label = "Output Devices",
                Kind = PluginSettingKind.Heading,
                Description = "Set a short alias to replace the OS device name.",
                DefaultValue = string.Empty
            }
        };
        foreach (var ep in outputs)
            list.Add(AliasField(ep));

        list.Add(new PluginSettingDescriptor
        {
            Key = "__heading_inputs",
            Label = "Input Devices",
            Kind = PluginSettingKind.Heading,
            DefaultValue = string.Empty
        });
        foreach (var ep in inputs)
            list.Add(AliasField(ep));

        list.Add(new PluginSettingDescriptor
        {
            Key = "__heading_bar_colors",
            Label = "Device Bar Colors",
            Kind = PluginSettingKind.Heading,
            Description = "Give a device's volume bar its own color, as a hex value such as "
                          + "#2196F3. Empty: the bar color above.",
            DefaultValue = string.Empty
        });
        foreach (var ep in outputs.Concat(inputs))
        {
            list.Add(new PluginSettingDescriptor
            {
                Key = AudioBarColorStore.KeyPrefix + ep.Id,
                Label = _aliasStore.Resolve(ep),
                Kind = AudioBarColorStore.ColorKind,
                DefaultValue = string.Empty
            });
        }

        var presentIds = new HashSet<string>(
            outputs.Select(e => e.Id).Concat(inputs.Select(e => e.Id)),
            StringComparer.Ordinal);

        var offlineIds = _aliasStore.KnownAliasedIds
            .Where(id => !presentIds.Contains(id))
            .ToList();

        if (offlineIds.Count > 0)
        {
            list.Add(new PluginSettingDescriptor
            {
                Key = "__heading_offline",
                Label = "Saved aliases (not connected)",
                Kind = PluginSettingKind.Heading,
                Description = "Clear the field to forget the alias.",
                DefaultValue = string.Empty
            });
            foreach (var id in offlineIds)
            {
                list.Add(new PluginSettingDescriptor
                {
                    Key = AudioAliasStore.KeyPrefix + id,
                    // The device name is a value, so only the fixed part is a key.
                    Label = string.Format(Tr("{0} (not connected)"), id),
                    Kind = PluginSettingKind.Text,
                    DefaultValue = string.Empty
                });
            }
        }

        list.Add(new PluginSettingDescriptor
        {
            Key = "__heading_sounds",
            Label = "Sound Playback",
            Kind = PluginSettingKind.Heading,
            Description = "Folder holding the audio files. After saving they show up in the "
                          + "command menu under Audio → Play Sound.",
            DefaultValue = string.Empty
        });
        list.Add(new PluginSettingDescriptor
        {
            Key = SoundLibrary.FolderKey,
            Label = "Sound folder",
            Kind = PluginSettingKind.Text,
            Description = "Full path to a folder with .wav, .mp3, .flac, .m4a or .aiff files "
                          + "(.ogg on Linux only). Sub-folders become sub-menus.",
            DefaultValue = string.Empty
        });
        list.Add(new PluginSettingDescriptor
        {
            Key = SoundLibrary.StopOnSecondPressKey,
            Label = "Stop on second press",
            Kind = PluginSettingKind.Toggle,
            Description = "Pressing the button again stops that sound instead of starting it "
                          + "a second time. Off: presses overlap.",
            DefaultValue = false
        });

        list.Add(new PluginSettingDescriptor
        {
            Key = "__heading_playback_device",
            Label = "Playback Device",
            Kind = PluginSettingKind.Heading,
            Description = "Device the sounds play on. Enable exactly one — with none enabled "
                          + "the system default device is used.",
            DefaultValue = string.Empty
        });
        foreach (var ep in outputs)
        {
            list.Add(new PluginSettingDescriptor
            {
                Key = PlaybackDeviceStore.TogglePrefix + ep.Id,
                Label = _aliasStore.Resolve(ep),
                Kind = PluginSettingKind.Toggle,
                DefaultValue = false
            });
        }

        // A selected device that is currently unplugged keeps its selection, so it needs a
        // toggle of its own — otherwise the choice could never be cleared again.
        var selectedId = _playbackDevices?.SelectedId;
        if (selectedId != null && outputs.All(e => e.Id != selectedId))
        {
            list.Add(new PluginSettingDescriptor
            {
                Key = PlaybackDeviceStore.TogglePrefix + selectedId,
                Label = string.Format(Tr("{0} (not connected)"), _aliasStore.Resolve(selectedId, selectedId)),
                Kind = PluginSettingKind.Toggle,
                Description = "Switch off to fall back to the system default device.",
                DefaultValue = true
            });
        }

        list.Add(new PluginSettingDescriptor
        {
            Key = "__heading_visibility",
            Label = "Visible Devices",
            Kind = PluginSettingKind.Heading,
            Description = "Hide a device from the touch-screen picker folders. Commands bound "
                          + "to a hidden device keep working.",
            DefaultValue = string.Empty
        });
        foreach (var ep in outputs.Concat(inputs))
        {
            list.Add(new PluginSettingDescriptor
            {
                Key = AudioVisibilityStore.TogglePrefix + ep.Id,
                // The device name is a value, so only the fixed part is a key.
                Label = string.Format(Tr("Hide {0}"), _aliasStore.Resolve(ep)),
                Kind = PluginSettingKind.Toggle,
                Description = "On: hidden from the device picker.",
                DefaultValue = false
            });
        }

        return list;
    }

    private static PluginSettingDescriptor AliasField(AudioEndpointInfo ep) => new()
    {
        Key = AudioAliasStore.KeyPrefix + ep.Id,
        Label = ep.FriendlyName,
        Kind = PluginSettingKind.Text,
        DefaultValue = string.Empty
    };
}
