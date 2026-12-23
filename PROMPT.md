# MASTER PROJECT PROMPT: BUILD NEXUS AI — AN INTELLIGENT WINDOWS SYSTEM OPTIMIZER

Act as a principal software architect, senior Windows systems engineer, AI/ML engineer, cybersecurity engineer, product designer, and full-stack desktop application developer.

Your task is to design, architect, develop, test, and deliver a complete, production-quality Windows desktop application named **NEXUS AI**.

This is not a prototype, mockup, proof of concept, or a simple Windows cleaner. Build a fully functional, lightweight, intelligent Windows optimization application with an integrated local AI model.

You are responsible for the complete implementation, including application architecture, frontend, backend, native Windows integration, AI integration, security, installation, model downloading, testing, documentation, and release packaging.

Do not stop after generating the initial project structure or UI. Continue implementing the actual functionality.

---

# 1. PRODUCT VISION

NEXUS AI is an AI-powered Windows system optimization utility.

Its primary objective is to intelligently analyze a Windows computer, identify unnecessary background activities and applications consuming system resources, explain what they do, and help users safely optimize their computers.

The application should:

- Scan running processes.
- Analyze CPU, RAM, disk and other resource consumption.
- Identify unnecessary background applications.
- Identify applications that unnecessarily launch at startup.
- Detect potentially resource-heavy background services.
- Understand what individual processes are used for.
- Identify applications that are idle or unnecessarily running.
- Provide intelligent optimization recommendations.
- Allow users to terminate approved unnecessary processes.
- Provide before-and-after performance reports.
- Offer configurable automatic optimization.
- Run AI inference completely locally using a downloaded Qwen3 model.

The application must prioritize system stability, user privacy, low resource consumption, and security.

# 2. TECHNOLOGY STACK

Use the following technology stack unless a genuine technical limitation requires an alternative. Explain any proposed deviation before implementing it.

### Desktop application
- C#
- .NET 10
- WinUI 3
- Windows App SDK
- MVVM architecture
- CommunityToolkit.Mvvm

### System monitoring and management
- System.Diagnostics
- Windows Management Instrumentation (WMI) where appropriate
- Windows Performance Counters
- Windows Registry APIs
- Windows Service Control Manager APIs
- Native Windows APIs where necessary

### AI engine
- Qwen3 1.7B as the initial recommended model.
- Qwen3 0.6B as a lightweight alternative.
- GGUF model format.
- llama.cpp for local inference.
- Quantized models, preferably Q4_K_M where available and suitable.
- Structured JSON responses from the AI model.

### Database
- SQLite
- Entity Framework Core

### Installer
- MSIX or another suitable Windows installer.
- Support a clean installation and upgrade process.
- Support downloading the AI model separately from the application.

Do not use Electron or a browser-based desktop framework. The application must be a native Windows desktop application.

# 3. APPLICATION ARCHITECTURE

Design the application using modular architecture with clear separation of responsibilities.

Create the following major modules:

1. NexusAI.Desktop
   - Windows desktop interface.
   - Navigation.
   - Dashboard.
   - User settings.
   - System reports.
   - Optimization controls.

2. NexusAI.Core
   - Business logic.
   - Domain models.
   - Interfaces.
   - Optimization rules.
   - Application configuration.

3. NexusAI.SystemMonitor
   - Process discovery.
   - CPU monitoring.
   - RAM monitoring.
   - Disk activity.
   - Startup application discovery.
   - Windows services discovery.
   - Process metadata collection.

4. NexusAI.AI
   - Local AI model management.
   - Model downloading.
   - Model verification.
   - llama.cpp integration.
   - Prompt management.
   - AI response parsing.
   - AI-powered process classification.

5. NexusAI.Optimizer
   - Process termination.
   - Startup management.
   - Safe optimization execution.
   - Optimization history.
   - Rollback where possible.

6. NexusAI.Security
   - Process protection.
   - Risk assessment.
   - Permission management.
   - Action validation.
   - Protected process registry.

7. NexusAI.Infrastructure
   - SQLite integration.
   - Logging.
   - Application settings.
   - File management.
   - Configuration persistence.

8. NexusAI.Tests
   - Unit tests.
   - Integration tests.
   - AI classification tests.
   - Security tests.

Keep the architecture modular and maintainable.

Do not create unnecessary abstraction layers that make a lightweight application unnecessarily complicated.

# 4. LOCAL AI MODEL INTEGRATION

This is one of the most important parts of the application.

The AI must run locally on the user's computer.

There must be no mandatory cloud AI dependency.

### Model selection

Initially support:

- Qwen3 1.7B GGUF.
- Qwen3 0.6B GGUF.

Use a compatible and verified quantized model.

Do not hardcode an assumed model download URL. Maintain model metadata in a configuration manifest containing:

- Model name.
- Model version.
- Model size.
- Download URL.
- SHA-256 checksum.
- Model format.
- Quantization.
- Minimum recommended memory.
- Model licence information.

Use trusted model repositories and verify their distribution and licensing terms.

### First-time installation experience

When a user installs and opens NEXUS AI for the first time:

1. Initialize the lightweight application.
2. Display a welcome screen.
3. Explain that NEXUS AI uses an on-device AI model.
4. Offer the user a model selection screen.
5. Display the model size and hardware requirements.
6. Allow the user to select Qwen3 1.7B or Qwen3 0.6B.
7. Allow the user to skip model installation temporarily.
8. Download the selected model.
9. Show download progress, percentage, downloaded size and estimated remaining time.
10. Verify the downloaded file using SHA-256.
11. Store the model in the application's dedicated model directory.
12. Initialize the local inference engine.
13. Perform a model health check.
14. Mark the model as ready.

If a download fails, support retry and resume where technically supported.

Never leave a partially downloaded model marked as ready.

### Model management screen

Build a dedicated AI Model Manager where users can:

- View installed models.
- Download additional models.
- Switch between installed models.
- Update models.
- Remove models.
- View model sizes.
- View model status.
- Check model compatibility.

### Inference engine

Integrate llama.cpp.

Use a suitable native integration or manage the llama.cpp inference process as a controlled background component.

Requirements:

- CPU inference must be supported.
- GPU acceleration should be optional.
- Model loading should be lazy.
- Do not load the model continuously when it is not needed.
- Support configurable model unloading after inactivity.
- Handle inference errors gracefully.
- Handle unavailable memory.
- Support cancellation of long-running inference.
- Do not block the UI during model loading or inference.

The AI must continue working without an internet connection after the model has been downloaded.

If the AI model is missing, the application must still support basic deterministic system monitoring and safe rule-based optimization.

# 5. SYSTEM SCANNING ENGINE

Build a comprehensive Windows system scanner.

The scanner must collect information about:

### Running processes

For each process, collect as much of the following as is safely and reliably available:

- Process ID.
- Parent process ID.
- Process name.
- Executable path.
- Application description.
- Publisher.
- Digital signature status.
- CPU utilization.
- RAM consumption.
- Private memory.
- Working set.
- Disk activity.
- Process start time.
- Process priority.
- Window visibility.
- Whether the process is responding.
- Whether it is associated with a foreground application.
- Whether it appears to be a background process.
- Whether it belongs to a Windows component.
- Whether it has an active user session.

Handle processes that cannot be inspected due to permissions or access restrictions.

Never assume that a process is unnecessary simply because it does not have a visible window.

### CPU monitoring

Implement:

- Current CPU usage.
- Per-process CPU usage.
- CPU usage history.
- Peak CPU consumption.
- Abnormal CPU consumption detection.

Use appropriate sampling intervals and avoid excessive polling.

### Memory monitoring

Implement:

- Total physical RAM.
- Used RAM.
- Available RAM.
- Memory usage percentage.
- Per-process memory consumption.
- Memory usage history.
- High-memory-consumption detection.

Do not classify Windows caching or standby memory as unnecessary usage without appropriate context.

### Disk monitoring

Implement:

- Disk utilization.
- Disk read/write activity where available.
- Per-process disk activity where supported.
- High disk activity detection.

### Startup application scanner

Identify:

- Startup applications.
- Registry startup entries.
- Startup folder entries.
- Scheduled tasks that launch applications.

Display their executable paths, publishers and available startup information.

Never automatically disable startup entries.

### Windows services scanner

Identify running Windows services and their descriptions.

Classify services conservatively.

Never automatically stop or disable Windows services.

# 6. AI INTELLIGENCE ENGINE

This is the central differentiating feature of NEXUS AI.

The AI must understand the context of running applications rather than simply checking memory consumption.

For example:

- A browser running with active user windows should normally be protected.
- A cloud synchronization application actively syncing files should be protected.
- An idle game launcher may be recommended for closure.
- An inactive application updater may be recommended for review.
- Windows Defender must be protected.
- Windows Update must be protected.

### Analysis process

1. System scanner collects process information.
2. Deterministic rules identify protected and known applications.
3. The scanner generates a normalized process inventory.
4. The AI receives relevant process metadata and resource statistics.
5. The AI classifies processes.
6. The AI provides a reason for each classification.
7. The safety engine independently validates the recommendations.
8. The dashboard displays the final recommendations.

### Classification categories

Every process must belong to one of these categories:

**SAFE TO REVIEW**
- Optional background utilities.
- Idle launchers.
- Nonessential background applications.
- Other candidates with sufficiently low risk.

**REQUIRES ATTENTION**
- Unknown applications.
- Processes with unclear purpose.
- Applications that may be performing background tasks.
- Processes with potentially disruptive termination consequences.

**PROTECTED**
- Windows core processes.
- Security applications.
- Critical services.
- Drivers and system components.
- Processes required by active applications.
- Other processes that cannot safely be terminated.

### AI response structure

Require the model to produce structured JSON.

Use a strict schema similar to:

{
  "process_name": "example.exe",
  "classification": "SAFE_TO_REVIEW",
  "confidence": 0.92,
  "purpose": "Background application updater",
  "reason": "No active user interaction detected.",
  "resource_usage": {
    "cpu_percent": 0.5,
    "memory_mb": 180
  },
  "recommended_action": "REVIEW_TERMINATION",
  "risk_level": "LOW",
  "requires_user_confirmation": true
}

Validate all AI responses against the application's schema.

Reject malformed, incomplete or invalid responses.

Never treat an AI-generated recommendation as authorization to execute an action.

The AI cannot override protected process rules.

### Important AI limitation

The AI must not claim to know the purpose of a process when there is insufficient evidence.

Use process metadata, executable path, publisher, signatures and trusted application information.

Unknown processes must be marked as unknown rather than guessed.

# 7. SAFETY AND SECURITY ENGINE

This module is critical.

A system optimizer must never compromise Windows stability.

Implement a strict safety policy.

### Protected processes

Maintain a protected process registry.

Protect:

- Windows kernel-related processes.
- Critical Windows system processes.
- Windows security services.
- Antivirus and endpoint protection services.
- Essential networking services.
- Critical login and authentication processes.
- Essential system management processes.
- Driver-related processes.
- Processes explicitly protected by the user.

Use multiple signals rather than relying only on process names.

### Process termination

Before termination:

1. Revalidate the process ID and executable identity.
2. Check whether the process is protected.
3. Check whether the executable is signed where applicable.
4. Check whether it belongs to an active user application.
5. Check whether there is evidence of active work or synchronization.
6. Check whether termination could cause data loss.
7. Require explicit user confirmation unless a carefully configured low-risk policy permits the action.
8. Execute the action using the appropriate Windows APIs.
9. Verify whether the process actually terminated.
10. Record the action and its result.

Guard against PID reuse and time-of-check/time-of-use vulnerabilities by retaining and revalidating process identity.

Never force-kill protected processes.

Never automatically terminate arbitrary unknown processes.

Never execute arbitrary PowerShell or shell commands generated by the AI.

The AI must never have unrestricted administrative privileges.

### Reversibility

Where possible:

- Record previous settings.
- Maintain an optimization history.
- Support restoration of startup entries.
- Support restoring modified application preferences.
- Explain actions that cannot be reversed, such as process termination.

Never claim an action is reversible if it isn't.

# 8. OPTIMIZATION ENGINE

Implement the following optimization capabilities.

### Process optimization

- Display unnecessary background process candidates.
- Display their resource consumption.
- Display their risk category.
- Allow users to select individual processes.
- Allow users to select multiple approved processes.
- Provide an Optimize Selected option.
- Require confirmation before execution.
- Show success or failure for every action.

### Startup optimization

- Display applications launching at startup.
- Show their publisher and executable path.
- Show available impact information.
- Allow users to disable startup entries manually.
- Support restoring previously disabled entries.

### Background application optimization

- Identify unnecessary background applications.
- Suggest changes.
- Never modify services automatically.
- Provide explanations and confirmation.

### Optimization reports

After each optimization, display:

- Processes terminated.
- RAM usage before and after.
- CPU usage before and after.
- Disk activity before and after.
- Total number of actions.
- Failed actions.
- Warnings.
- Actual measured performance changes.

Do not invent performance improvements or claim that a particular amount of memory was freed unless it was measured.

# 9. SMART OPTIMIZATION MODES

Create three operating modes.

### Manual Mode

- AI scans the system.
- AI produces recommendations.
- User reviews each recommendation.
- User selects actions.
- Application executes approved actions.

This should be the default mode.

### Assisted Mode

- AI identifies low-risk candidates.
- Application groups recommendations.
- User approves the group.
- Application performs the selected optimizations.

### Automatic Mode

Allow users to configure automatic optimization.

Requirements:

- Automatic mode must be explicitly enabled by the user.
- Only explicitly permitted, low-risk actions can be automated.
- Protected and unknown processes are never automatically terminated.
- Respect application exclusions.
- Never terminate processes associated with active user work.
- Maintain a complete audit log.
- Provide a global emergency disable switch.

Do not use AI confidence alone as a safety decision.

# 10. USER INTERFACE AND DESIGN

The application must have a modern, premium, minimal and professional desktop UI.

Design inspiration:

- Windows 11 native design language.
- Fluent Design.
- Modern system monitoring dashboards.
- Clean layouts.
- Subtle animations.
- Rounded cards.
- Professional typography.
- Minimal visual clutter.
- Dark and light themes.

Avoid the appearance of an outdated PC cleaner or antivirus application.

### Navigation

Create a left sidebar with:

1. Dashboard
2. System Scan
3. Processes
4. Startup Apps
5. Services
6. AI Assistant
7. Optimization History
8. AI Model Manager
9. Settings

### Dashboard

The dashboard should contain:

**System overview**
- CPU usage.
- RAM usage.
- Disk activity.
- Running processes.
- Background processes.
- System uptime.

**AI health analysis**
- Overall system assessment.
- Number of optimization opportunities.
- High-resource processes.
- Potential resource savings.
- Security and safety warnings.

**Quick actions**
- Scan System.
- Analyze with AI.
- Optimize Selected.
- View Process List.

**Performance charts**
- CPU usage over time.
- RAM usage over time.
- Disk activity over time.

All information must come from real system monitoring data.

Do not use placeholder numbers or fake optimization statistics in the production application.

### Processes screen

Create a detailed process table with:

- Process name.
- PID.
- CPU.
- Memory.
- Publisher.
- Application type.
- AI classification.
- Risk level.
- Recommended action.

Provide:

- Search.
- Sorting.
- Filtering.
- Process details.
- AI explanation.
- Individual termination.
- Multi-selection.

### AI Assistant

Build a conversational local AI assistant.

Example questions:

- Why is my computer using so much RAM?
- Which applications are unnecessarily running?
- What is consuming the most CPU?
- Is this background process safe to close?
- What can I optimize right now?
- Why is my PC becoming slower?

The assistant must use actual system inventory and must not fabricate system information.

### Settings

Include:

- Theme.
- Model selection.
- Model unloading timeout.
- CPU/GPU inference preferences.
- Scan frequency.
- Optimization mode.
- Startup preferences.
- Protected applications.
- Excluded applications.
- Automatic optimization settings.
- Privacy settings.
- Logging settings.

# 11. PERFORMANCE REQUIREMENTS

NEXUS AI must not become another resource-heavy background application.

This is a core product requirement.

Targets:

- Lightweight idle memory footprint.
- Minimal idle CPU utilization.
- No continuous AI inference.
- No unnecessary network requests.
- No excessive system polling.
- Efficient process enumeration.
- Background tasks must be asynchronous.
- UI must remain responsive.
- AI model must load only when necessary.
- AI model must unload after configured inactivity.
- No mandatory background service unless technically necessary.

Establish measurable performance benchmarks.

Do not sacrifice system stability for small performance gains.

# 12. PRIVACY

Privacy is a major selling point.

Implement a local-first architecture.

Requirements:

- Process inventories stay on the user's device.
- AI inference happens locally.
- No mandatory cloud connection.
- No telemetry by default.
- No transmission of installed application inventories.
- No hidden analytics.
- No collection of personal files.
- No scanning of document contents.
- Clear privacy documentation.

Only internet access necessary for model downloading and explicitly requested updates should be required.

After model installation, core functionality must work offline.

# 13. DATABASE AND LOGGING

Use SQLite for persistent application information.

Store:

- User settings.
- Model information.
- Optimization history.
- Scan history.
- Excluded applications.
- Protected applications.
- User preferences.
- Performance snapshots.

Implement structured logging.

Never store sensitive information unnecessarily.

Implement log rotation and configurable retention.

# 14. ERROR HANDLING

Handle:

- Access denied.
- Protected process detection.
- Process disappearing during scanning.
- Process termination failure.
- Invalid process metadata.
- AI model initialization errors.
- Missing model files.
- Model checksum mismatch.
- Insufficient memory.
- Network interruption.
- Failed model downloads.
- Corrupted database.
- Unsupported Windows versions.
- Native runtime failures.

Display understandable error messages.

The application must never crash because an individual process cannot be inspected.

# 15. TESTING

Write actual automated tests.

Include:

### Unit tests
- Process classification.
- Safety rules.
- Resource calculations.
- AI response validation.
- Model manager logic.
- Optimization policies.

### Integration tests
- Process enumeration.
- Performance monitoring.
- SQLite operations.
- Model initialization.
- AI inference.
- Model download verification.

### Security tests
- Protected process rejection.
- PID reuse protection.
- Invalid AI response rejection.
- Unauthorized termination rejection.
- Privilege escalation prevention.
- Path validation.
- Model integrity validation.

Use mock processes and controlled test fixtures wherever real process termination would be unsafe.

Never run destructive tests against critical Windows processes.

# 16. INSTALLER AND DISTRIBUTION

Deliver a professional Windows installation experience.

The installer should:

- Install the application.
- Create Start Menu shortcuts.
- Optionally create a desktop shortcut.
- Initialize application directories.
- Launch the onboarding experience.
- Allow model download during first launch.
- Support installation without downloading the model.
- Support application upgrades.
- Preserve user settings during upgrades.
- Handle model files separately from application updates.

Do not bundle a large model inside the base installer.

Distribute the AI model separately.

Ensure model downloads are verified against a trusted manifest.

# 17. PROJECT STRUCTURE AND DOCUMENTATION

Create a clean repository structure.

Include:

- Solution file.
- All application projects.
- Shared libraries.
- UI resources.
- Configuration files.
- Model manifest.
- Tests.
- Installer configuration.
- Build scripts.
- Development scripts.
- README.md.
- ARCHITECTURE.md.
- SECURITY.md.
- PRIVACY.md.
- CONTRIBUTING.md.

Document:

- How to install dependencies.
- How to build the solution.
- How to run the application.
- How to download the model.
- How to configure llama.cpp.
- How to execute tests.
- How to generate the Windows installer.
- How to troubleshoot common issues.

# 18. DEVELOPMENT EXECUTION PLAN

Do not attempt to generate a massive amount of unverified code in one pass.

Execute the project in the following phases.

**Phase 1: Architecture and foundation**
- Inspect the development environment.
- Check the installed .NET SDK and Windows SDK.
- Create the solution.
- Establish project references.
- Implement dependency injection.
- Implement MVVM.
- Create the initial UI shell.
- Create SQLite infrastructure.

**Phase 2: Windows system monitoring**
- Implement process discovery.
- Implement CPU and RAM monitoring.
- Implement disk monitoring.
- Implement startup discovery.
- Implement service discovery.
- Create process inventory models.

**Phase 3: Local AI integration**
- Integrate llama.cpp.
- Implement model management.
- Implement model downloading.
- Implement SHA-256 verification.
- Implement lazy model loading.
- Integrate Qwen3.
- Implement structured AI classification.

**Phase 4: Safety engine**
- Implement protected process policies.
- Implement risk classification.
- Implement process identity validation.
- Implement permission checks.
- Implement safe termination workflows.

**Phase 5: Optimization engine**
- Implement process optimization.
- Implement startup management.
- Implement optimization history.
- Implement before-and-after measurement.

**Phase 6: Complete UI**
- Finish dashboard.
- Finish processes page.
- Finish system scanner.
- Finish startup management.
- Finish services page.
- Finish AI assistant.
- Finish model manager.
- Finish settings.

**Phase 7: Testing and hardening**
- Execute automated tests.
- Resolve compilation errors.
- Resolve runtime errors.
- Test offline functionality.
- Test installation and upgrades.
- Test low-memory conditions.
- Validate protected process safeguards.

**Phase 8: Release**
- Create production build.
- Generate installer.
- Validate clean installation.
- Validate model download.
- Validate offline operation.
- Produce final documentation.

# 19. IMPORTANT DEVELOPMENT INSTRUCTIONS

Follow these rules throughout development.

1. Do not simply provide code snippets. Create and modify actual project files.
2. Do not stop after architecture documentation.
3. Do not create nonfunctional buttons.
4. Do not create fake dashboards.
5. Do not use hardcoded system statistics.
6. Do not leave critical functionality as TODO comments.
7. Do not silently replace a requested feature with a mock implementation.
8. Do not compromise Windows security to simplify implementation.
9. Do not give the AI unrestricted system access.
10. Do not require paid APIs.
11. Do not introduce unnecessary dependencies.
12. Do not use Electron.
13. Do not bundle unnecessary background services.
14. Do not automatically terminate unknown processes.
15. Do not disable Windows services automatically.
16. Do not claim that the application improves performance unless actual measurements support the claim.

Use clean, readable, maintainable and production-quality code.

Follow SOLID principles where appropriate.

Use dependency injection.

Use asynchronous programming correctly.

Use cancellation tokens for long-running operations.

Use structured logging.

Use explicit interfaces between modules.

Validate all external inputs.

Handle exceptions at appropriate boundaries.

Keep the UI responsive.

# 20. COPILOT WORKFLOW

Before starting:

1. Inspect the complete repository.
2. Inspect the available development environment.
3. Identify any existing code or configuration that should be preserved.
4. Create a detailed implementation plan.
5. Identify architectural risks and technical dependencies.

Then begin implementation.

Do not wait for me to approve every phase.

Make reasonable engineering decisions independently.

If you encounter a technical limitation, explain it briefly and implement the safest practical alternative.

If a feature requires a dependency, configure and integrate it.

If a model download source is unavailable, do not invent a working URL. Implement the model manager with verified configuration and report what needs to be configured.

After completing each phase:

- Build the solution.
- Run relevant tests.
- Fix errors.
- Update documentation.
- Move to the next phase.

Maintain a DEVELOPMENT_STATUS.md file that tracks:

- Completed functionality.
- In-progress functionality.
- Pending functionality.
- Known issues.
- Test results.
- Build status.

At the end, provide:

1. Complete solution architecture.
2. Project directory structure.
3. List of implemented features.
4. AI model integration details.
5. Build and execution instructions.
6. Installer generation instructions.
7. Test results.
8. Known limitations.
9. Remaining work, if any.

# FINAL OBJECTIVE

Deliver a complete, functional, lightweight, secure, native Windows application called NEXUS AI.

The final product should feel like a polished commercial Windows utility, not a student project or a basic PC cleaner.

It should intelligently understand what is running on the computer, identify genuine optimization opportunities, explain its recommendations, and safely help users reclaim resources.

The AI must run locally using Qwen3, with no mandatory cloud AI dependency.

Prioritize actual functionality, Windows compatibility, reliability, performance, privacy, and security over unnecessary visual effects or feature count.

**Start by inspecting the repository and implementing the project. Do not stop at the planning stage.**s