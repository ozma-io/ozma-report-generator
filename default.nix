{
  stdenv,
  dotnet-sdk_10,
  buildFHSEnv,
  writers,
}: let
  dotnet = dotnet-sdk_10;
in
  buildFHSEnv {
    name = "ozma-report-generator";
    targetPkgs = pkgs:
      with pkgs; [
        alejandra
        dotnet
        zlib
        mono
        lttng-ust
        libunwind
        krb5
        lldb
        openssl
        unoconv
        # Required for vsdbg
        icu
      ];
    extraOutputsToInstall = ["dev"];
    profile = ''
      export DOTNET_ROOT=${dotnet}
    '';
    runScript = writers.writeBash "run-script" ''
      if [ "$#" = 0 ]; then
        exec "''${SHELL:-bash}"
      else
        exec "$@"
      fi
    '';
  }
