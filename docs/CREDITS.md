# Project credits and licenses

ZMS integrates the Windows launcher, GPU profiles, splat densification and photo-detail workflow. The reconstruction models and renderer come from the projects below. Each license listed here applies to its named component.

| Component | Role in ZMS PERF-GS | Upstream sources |
| --- | --- | --- |
| TripoSplat · TripoAI / VAST | Generates a complete object from one image. The VAST release includes the diffusion model and Gaussian decoder under the MIT license. | [Source](https://github.com/VAST-AI-Research/TripoSplat) · [Model card and weights](https://huggingface.co/VAST-AI/TripoSplat) |
| InfiniSplat v1 · ZJU3DV | Reconstructs a scene from one RGB image using `infinisplat_rgb.ckpt`. The source uses the Project Registration License v1.0. The checkpoint repository includes an Apache 2.0 license. | [Source and registration terms](https://github.com/zju3dv/InfiniSplat#license-and-project-use) · [Model card](https://huggingface.co/PLUS-WAVE/InfiniSplat) · [Checkpoint repository license](https://huggingface.co/PLUS-WAVE/InfiniSplat/blob/main/LICENSE) |
| PERF-GS · Electronic Arts | Renders the splats in the local viewer and provides the differentiable renderer for photo-detail fitting. The engine uses the BSD 3-Clause license. | [Source](https://github.com/electronicarts/perf-gs) · [License](https://github.com/electronicarts/perf-gs/blob/master/LICENSE) · [Third-party notices](https://github.com/electronicarts/perf-gs/blob/master/NOTICE.md) |

**Using InfiniSplat in an organization.** The authors allow academic research, education, evaluation and personal use without registration. A company, university or other organization using the software in a project must register that project before use, including for internal or noncommercial work. [Terms and registration form](https://github.com/zju3dv/InfiniSplat#license-and-project-use)

## Image processing and runtime

- **BiRefNet** extracts the foreground in object mode. The upstream project uses the MIT license. [Project and license](https://github.com/ZhengPeng7/BiRefNet/blob/main/LICENSE)
- **DINOv3** supplies visual features. Meta provides the code and weights under its DINOv3 license. [Project](https://github.com/facebookresearch/dinov3) · [License](https://github.com/facebookresearch/dinov3/blob/main/LICENSE.md)
- **FLUX.2 autoencoder** encodes the input image for TripoSplat. Black Forest Labs releases this autoencoder under Apache 2.0. [Autoencoder release](https://github.com/black-forest-labs/flux2#flux2-autoencoder)
- **Depth Pro** estimates depth in the InfiniSplat RGB pipeline. The bundled implementation carries Apple's license. [Project](https://github.com/apple-aiml-research/ml-depth-pro) · [License](https://github.com/apple-aiml-research/ml-depth-pro/blob/main/LICENSE)
- **PyTorch and torchvision** run inference with CUDA. **SlangPy** runs the renderer on Vulkan. The portable Windows folder includes license texts for the bundled runtimes, libraries and model components. [PyTorch](https://pytorch.org/) · [SlangPy](https://github.com/shader-slang/slangpy)
- **Python** runs in two private environments. Setup obtains the Windows embedded distribution for the viewer from the Python Software Foundation and the inference build from Astral’s python-build-standalone project. The runtime manifest lists the version, source URL and digest of each downloaded library. [Python for Windows](https://www.python.org/downloads/windows/) · [python-build-standalone](https://github.com/astral-sh/python-build-standalone) · [Runtime manifest](../installer/runtime/runtime-lock.json)
