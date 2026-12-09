// Builds and runs a consumer of the packed Translations packages on one .NET SDK, by default 10.0.115: the 10.0.1xx band,
// whose compiler is Roslyn 5.0, the oldest Translations supports (sdk#1454, D088.6). The bundled source generator must load
// there (no CS8032 or CS9057) and produce the typed catalog, and a compiler older than the generator's Roslyn 4.14 must
// stop the build with RAXTR0112 instead of skipping it.
//
//   bun eng/verify-sdk-band.mjs [--sdk 10.0.115] [--dotnet <dotnet executable>] [--version <package version>]
//
// Pack first (bun eng/run.mjs pack). The SDK must be installed beside the given dotnet: CI uses actions/setup-dotnet,
// locally dotnet-install.sh --version 10.0.115 --install-dir <temporary directory>. The consumer's global.json selects
// exactly that SDK, without roll-forward.
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { parseArgs } from "node:util";
import { root, workspace } from "./run.mjs";

// The compiler of the oldest supported band.
const expectedCompiler = { "10.0.1": "roslyn5.0" };

function dotnet(executable, args, cwd, environment) {
  console.log(`\n> dotnet ${args.join(" ")}`);
  const result = spawnSync(executable, args, { cwd, env: { ...process.env, ...environment }, encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
  if (result.error) throw result.error;
  const output = `${result.stdout}${result.stderr}`;
  process.stdout.write(output);
  return { status: result.status, output };
}

function project(version, extra = "") {
  return `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="RunicArtifex.Translations" Version="[${version}]" />
    <PackageReference Include="RunicArtifex.Translations.Build" Version="[${version}]" PrivateAssets="all" />${extra}
  </ItemGroup>
</Project>
`;
}

export function verifySdkBand({ sdk = "10.0.115", executable = "dotnet", version = workspace.version } = {}) {
  const nuget = resolve(root, "artifacts/packages/nuget");
  for (const id of ["RunicArtifex.Translations", "RunicArtifex.Translations.Build"])
    assert.ok(existsSync(join(nuget, `${id}.${version}.nupkg`)), `Pack ${id} ${version} first (bun eng/run.mjs pack)`);
  const directory = mkdtempSync(join(tmpdir(), "rax-translations-sdk-band-"));
  console.log(`SDK ${sdk} consumer: ${directory}`);
  const environment = {
    NUGET_PACKAGES: join(directory, "nuget-cache"),
    DOTNET_CLI_HOME: join(directory, "dotnet-home"),
    DOTNET_CLI_TELEMETRY_OPTOUT: "1",
    DOTNET_NOLOGO: "1",
  };
  try {
    writeFileSync(join(directory, "NuGet.config"), `<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear/><add key="candidate" value="${nuget}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><clear/><packageSource key="candidate"><package pattern="RunicArtifex.Translations*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping></configuration>
`);
    writeFileSync(join(directory, "global.json"), JSON.stringify({ sdk: { version: sdk, rollForward: "disable" } }) + "\n");
    const consumer = join(directory, "consumer");
    mkdirSync(join(consumer, "translations"), { recursive: true });
    writeFileSync(join(consumer, "Consumer.csproj"), project(version));
    writeFileSync(join(consumer, "translations", "rax.json"),
      '{"schemaVersion":1,"catalog":"app","code":{"namespace":"Consumer","className":"AppText"},"baseLocale":"en","locales":["en","de"]}\n');
    writeFileSync(join(consumer, "translations", "en.ramf2"), "greeting = Hello, {$name}!\n");
    writeFileSync(join(consumer, "translations", "de.ramf2"), "greeting = Hallo, {$name}!\n");
    writeFileSync(join(consumer, "Program.cs"), `using Consumer;
foreach (string locale in new[] { "en", "de" })
    Console.WriteLine(new AppText(await AppTextCatalog.CreateManagerAsync(locale)).Messages.greeting(name: "Runic"));
`);

    const selected = dotnet(executable, ["--version"], consumer, environment);
    assert.equal(selected.status, 0, `SDK ${sdk} is not installed beside ${executable}`);
    assert.equal(selected.output.trim(), sdk, `global.json selected SDK ${selected.output.trim()}, not ${sdk}`);
    const compiler = dotnet(executable, ["msbuild", "Consumer.csproj", "-getProperty:CompilerApiVersion"], consumer, environment);
    assert.equal(compiler.status, 0, "could not read CompilerApiVersion");
    const band = Object.keys(expectedCompiler).find(prefix => sdk.startsWith(prefix));
    if (band) assert.equal(compiler.output.trim(), expectedCompiler[band], `SDK ${sdk}'s compiler`);

    // The build log keeps CS8032 (the generator cannot load) and CS9057 (built against a newer Roslyn) visible, which
    // TreatWarningsAsErrors already makes fatal; check them by name too, so the failure says what happened.
    const build = dotnet(executable, ["build", "Consumer.csproj", "--configuration", "Release", "--configfile", join(directory, "NuGet.config")], consumer, environment);
    for (const code of ["CS8032", "CS9057"]) assert.ok(!build.output.includes(code), `SDK ${sdk} reported ${code}: the Translations generator did not load`);
    assert.equal(build.status, 0, `the consumer did not build on SDK ${sdk}`);
    const run = dotnet(executable, ["run", "--project", "Consumer.csproj", "--configuration", "Release", "--no-build"], consumer, environment);
    assert.equal(run.status, 0, `the consumer did not run on SDK ${sdk}`);
    assert.deepEqual(run.output.trim().split(/\r?\n/).map(line => line.trim()), ["Hello, Runic!", "Hallo, Runic!"], "typed AppText output");

    // A compiler older than the generator's Roslyn 4.14 must fail with RAXTR0112, not skip the generator (CS9057) and leave
    // AppText missing. No .NET 10 SDK has one, so report the compiler as roslyn4.12 (Visual Studio 17.12's): the guard
    // reads CompilerApiVersion, the property NuGet also selects analyzer folders by.
    const rejected = dotnet(executable, ["build", "Consumer.csproj", "--configuration", "Release", "--no-restore", "-p:CompilerApiVersion=roslyn4.12"], consumer, environment);
    assert.notEqual(rejected.status, 0, "a roslyn4.12 compiler built without RAXTR0112");
    assert.ok(rejected.output.includes("error RAXTR0112") && rejected.output.includes("roslyn4.12"), "a roslyn4.12 compiler did not fail with RAXTR0112");
    console.log(`\nSDK ${sdk} (${compiler.output.trim()}): the consumer built and ran with typed AppText; roslyn4.12 failed with RAXTR0112.`);
  } finally {
    rmSync(directory, { recursive: true, force: true });
  }
}

if (import.meta.main) {
  const { values } = parseArgs({ options: { sdk: { type: "string" }, dotnet: { type: "string" }, version: { type: "string" } } });
  verifySdkBand({ sdk: values.sdk, executable: values.dotnet, version: values.version });
}
