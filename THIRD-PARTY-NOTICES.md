# Third-party notices

## Meerkat

Parts of this repository are taken or adapted from [Meerkat](https://github.com/dominique-boerner/meerkat),
including its draft of a Linux app:

- `.github/workflows/release.yml`: the release workflow of Meerkat's plugin template, with the path of the
  project changed
- `tests/Meerkat.Plugins.Moonlight.Tests/Headless.cs`: taken nearly unchanged from a test helper of the Linux app
  (`linux/tests/Meerkat.Linux.Views.ServerServices.Tests/Headless.cs`), with one method added.
- `.editorconfig`: taken from Meerkat, with the line ending changed.
- `Directory.Build.props` and the project files: partly modelled on those of Meerkat and its plugin template.
- The `.axaml` files under `Meerkat.Plugins.Moonlight/Views`: follow the markup and styles of Meerkat's own views.

Meerkat is under the MIT License:

```
MIT License

Copyright (c) 2026 Meerkat contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## NuGet packages

Referenced by the build or the tests; none of their code is in this repository.

| Package | Version | License | Holder |
| --- | --- | --- | --- |
| DominiqueBoerner.Meerkat.Abstractions, DominiqueBoerner.Meerkat.Ssh | 2.0.0 | MIT | Meerkat contributors |
| Avalonia, Avalonia.Headless, Avalonia.Skia | 12.2.1 | MIT | The AvaloniaUI Project |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | .NET Foundation and Contributors |
| Microsoft.Extensions.DependencyInjection | 10.0.15 | MIT | Microsoft |
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT | Microsoft |
| xunit | 2.9.3 | Apache-2.0 | .NET Foundation |
| xunit.runner.visualstudio | 4.0.1 | Apache-2.0 | .NET Foundation |

## Programs and libraries used but not included

Moonlight, Sunshine, `libxcb` (called at run time) and `python-xlib` (imported by the test stand-in) are not part
of this repository and are not distributed with it.

## Trademarks

This project is not affiliated with or endorsed by the Moonlight project, LizardByte (Sunshine), Valve (Steam)
or the Meerkat project. Moonlight, Sunshine, Steam and other names belong to their owners and are used only to
say what the plugin works with.
