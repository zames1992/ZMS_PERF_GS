# ZMS PERF-GS

Turn one image into a **3D Gaussian splat scene** on a Windows PC. Drop in a photo, wait for the viewer to open, and orbit the result or explore the depth of the original shot. Reconstruction runs locally on an NVIDIA GPU.

**[Download the Windows x64 installer](https://github.com/zames1992/ZMS_PERF_GS/raw/refs/heads/main/download/ZMS-PERF-GS-Setup.exe)** · **[Installation and illustrated user guide (PDF)](docs/ZMS-PERF-GS-User-Guide.pdf)**

![A single input image of an original movie camera model alongside views rendered from the reconstructed Gaussian splats](docs/images/preview.png)

[Try the example image](docs/images/example-input.png) · [Sources and licenses](docs/CREDITS.md)

## Install on Windows

1. Use 64-bit Windows 10 or 11, an NVIDIA RTX GPU and a current driver with CUDA 12.8 and Vulkan support. Allow **30 GB of free disk space** for setup. [NVIDIA drivers](https://www.nvidia.com/en-us/drivers/)
2. Open **ZMS-PERF-GS-Setup.exe**. Leave the suggested folder or choose a new or empty folder on a local drive. Click **Install**. If Microsoft’s Visual C++ x64 runtime is missing, setup downloads the Microsoft-signed installer and Windows may ask for administrator approval.
3. Keep the internet connection available for the **10.77 GB download**. The six model files account for **6.92 GB**. The other **3.85 GB** contain the two private Python environments, CUDA-enabled PyTorch and viewer libraries. Setup checks their sizes and SHA-256 hashes. If the download stops, reopen setup and select the same folder to reuse the cache.
4. Click **Open app**. On subsequent runs, open **ZMS_PERF_GS.exe** from the installed folder. The default is `%LOCALAPPDATA%\Programs\ZMS_PERF_GS`. The models and libraries stay on your PC, so you can reconstruct and view scenes offline. Your output goes in the **Scenes** subfolder.

Setup uses Windows PowerShell 5.1 and .NET Framework. It supplies its own Python and CUDA libraries. When installing for an organization, check the InfiniSplat project-registration terms. [Component licenses](docs/CREDITS.md) · [Installer source](installer) · [Model downloads](installer/payload/models.json) · [Runtime downloads](installer/runtime/runtime-lock.json)

The setup executable is unsigned. To verify this download, run `Get-FileHash .\ZMS-PERF-GS-Setup.exe` in PowerShell from the download folder. Its SHA-256 is `612ad54a2781889aed3adcaba2547d119a7864dca23d47caa4ddd5dc2ab35db1`.

## Choose what to reconstruct

| Mode | Best input | What you can explore |
| --- | --- | --- |
| **360° Object** | One clearly outlined object. A transparent PNG also works. | TripoSplat isolates the subject and generates a full object. You can orbit it from any side. Details hidden in the photo are predictions. |
| **Photo Scene** | A room, landscape or a shot with several subjects. | InfiniSplat RGB estimates depth across the frame. Small camera movements reveal the layering of the scene. Large turns can expose gaps behind the visible surfaces. |

## Make your first scene

1. Start **ZMS_PERF_GS.exe** from the installed folder. Keep the launcher together with its `app`, `engine` and `runtime` folders.
2. Leave **Processing profile** and **Graphics adapter** on **Automatic** for your first run. Choose **360° Object** or **Photo Scene**.
3. Drop a JPG, PNG, WebP or BMP into the window, or click **Add photos…**. If you select several images, each becomes a separate scene.
4. Explore the result in the viewer. Click **Scenes folder** to find `scene.ply`. Keep the accompanying `scene.json` with it to preserve the starting camera and the viewer’s object controls.

<img src="docs/images/interface.png" alt="ZMS PERF-GS launcher with 360° Object, Increase density and automatic GPU selection" width="620">

## Shape and surface detail

- **Increase density** adds smaller splats to eligible surfaces. It can make an existing surface look more continuous. You can also use **Densify PLY…** to save a denser copy of an existing Gaussian PLY.
- **Photo detail** aligns the generated object with the input and refines colors on surfaces visible in the photo. The app keeps the generated texture when the match is unreliable.
- **Alternate shape** generates a second interpretation of the same subject. Compare the side and back views to choose the silhouette you prefer.

## Example reconstruction

This example starts with a single transparent image of a model movie camera. On an RTX 3090, **360° Object** produced 262,144 splats. **Increase density** brought the exported PLY to **458,752 splats**. The turntable shows that one exported scene from different camera positions. The shape and colors on the far side come from the reconstruction.

![A full orbit around the reconstructed movie camera](docs/images/turntable.gif)

## GPU and viewer

Use 64-bit Windows 10 or 11 and a current NVIDIA driver with CUDA 12.8 and Vulkan support. Python and the reconstruction models come with the Windows package. **Graphics adapter** selects a physical GPU. **Processing profile** sets the workload, including object splat count, scene resolution and the photo-detail budget. The app accounts for free video memory when applying a profile.

The GeForce **RTX 3090 (24 GB)** was used to verify both reconstruction modes, density, photo refinement and the Vulkan viewer. **Automatic** selects its 24 GB tier when at least 16 GiB is free. The guide lists all 20 manual desktop GeForce RTX profiles and their budgets.

| Viewer action | 360° Object | Photo Scene |
| --- | --- | --- |
| Look around | Drag or use WASD to orbit | Drag to look, WASD to move, Q / E for height |
| Mouse wheel | Zoom | Change movement speed |
| C · F1 · P | Return to the starting camera · Show controls · Save a PNG | Return to the saved camera · Show controls · Save a PNG |

## How it works

ZMS handles the image queue, GPU selection, export and optional surface refinement. **TripoSplat** generates objects. **InfiniSplat RGB** reconstructs whole views. The **Electronic Arts PERF-GS** renderer displays the exported Gaussians using Vulkan. Each component has its own license. [TripoSplat](https://github.com/VAST-AI-Research/TripoSplat) · [InfiniSplat](https://github.com/zju3dv/InfiniSplat) · [PERF-GS](https://github.com/electronicarts/perf-gs) · [Full credits and model links](docs/CREDITS.md)
