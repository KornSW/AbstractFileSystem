# Copilot Instructions

## Project Guidelines
- In AbstractFileSystem, mount aggregation belongs in the core pipe layer (dotnet/src/AbstractFileSystem/Pipes: AfsAggregationPipe, AfsCachingPipe, AfsEncryptionPipe). AfsAggregationPipe is initialized from the mount configuration and, being an IAfsRepository wrapper, is published as a regular endpoint. Always inspect existing pipe stubs before adding parallel abstractions in UI/Explorer layers.