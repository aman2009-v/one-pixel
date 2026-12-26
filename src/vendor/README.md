# Vendor setup

Download the appropriate official Windows x64 PresentMon command-line executable from the [Intel PresentMon repository](https://github.com/GameTechDev/PresentMon). Place it at `src/vendor/PresentMon.exe` before building. It is intentionally not committed here; the project embeds it at compile time. Preserve the included PresentMon MIT notice. NAudio.Wasapi is restored through NuGet and its notice is retained. WebView2 is restored through NuGet and requires the corresponding runtime.

This snapshot does not pin or independently verify the externally sourced PresentMon version; verify CLI compatibility before distributing a build.
