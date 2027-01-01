package com.maz.client.module;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

public class ModuleManager {

    private final List<Module> modules = new ArrayList<>();
    private final Map<String, Module> modulesByName = new HashMap<>();
    private volatile Module[] enabledModules = new Module[0];

    public void register(Module module) {
        modules.add(module);
        modulesByName.put(normalize(module.getName()), module);
        if (module.isEnabled()) {
            rebuildEnabledModules();
        }
    }

    public List<Module> getModules() {
        return modules;
    }

    public Module getModule(String name) {
        if (name == null) {
            return null;
        }
        return modulesByName.get(normalize(name));
    }

    /**
     * Called when a registered module changes state. Rebuilding is infrequent
     * (only toggles/config loads), while tick() runs 20 times per second.
     */
    public void onModuleStateChanged(Module module) {
        if (module == null || modulesByName.get(normalize(module.getName())) != module) {
            return;
        }
        rebuildEnabledModules();
    }

    private void rebuildEnabledModules() {
        List<Module> active = new ArrayList<>();
        for (Module module : modules) {
            if (module.isEnabled()) {
                active.add(module);
            }
        }
        enabledModules = active.toArray(Module[]::new);
    }

    public void tick() {
        // Snapshot replacement avoids allocating or scanning disabled modules each tick.
        // The enabled check preserves correct behavior if another module toggles this one
        // during the same tick.
        Module[] active = enabledModules;
        for (Module module : active) {
            if (module.isEnabled()) {
                module.onTick();
            }
        }
    }

    private static String normalize(String name) {
        return name.toLowerCase(Locale.ROOT);
    }
}
