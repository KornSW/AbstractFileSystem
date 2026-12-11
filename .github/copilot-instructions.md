# Copilot Instructions

## Project Guidelines
- In AbstractFileSystem, mount aggregation belongs in the core pipe layer (dotnet/src/AbstractFileSystem/Pipes: AfsAggregationPipe, AfsCachingPipe, AfsEncryptionPipe). AfsAggregationPipe is initialized from the mount configuration and, being an IAfsRepository wrapper, is published as a regular endpoint. Always inspect existing pipe stubs before adding parallel abstractions in UI/Explorer layers.

## Testing Guidelines
- Do not repeatedly try to launch/inspect GUI apps (WebView2/Desktop) or long-running hosts via terminal when it hangs; instead, use in-memory tests (e.g. TestServer) or defer the manual GUI test to the end and explicitly ask the user to perform it (with concrete steps like F5 + F12 console/network).
- In the Visual Studio Copilot agent environment, do not use terminal commands (run_command_in_terminal) or scan local NuGet caches/file system via shell - they hang and hurt productivity. Use only IDE tools (get_file, grep_search, create_file, replace_string_in_file, run_build, run_tests).