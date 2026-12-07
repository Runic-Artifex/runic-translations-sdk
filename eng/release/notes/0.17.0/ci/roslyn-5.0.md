- CI builds and runs a consumer of the packed packages on .NET SDK 10.0.115,
  the oldest supported band (`Packed consumer / SDK 10.0.115`,
  `eng/verify-sdk-band.mjs`), and the Generator suite fails when a shipped Roslyn
  component builds against a Roslyn newer than 5.0.
