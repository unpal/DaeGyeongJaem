using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// EditorBuildSettings.asset을 수정하지 않고 빠른 개발용 Windows64 빌드를 생성하는 CLI/메뉴 유틸리티.
/// CLI 예시:
///   unity build . --target StandaloneWindows64 --execute-method DotoriFastBuilder.BuildFromCommandLine \
///     --output Builds/dotoriT1_v1/dotoriT1_v1.exe --args "-buildScenes Assets/Scenes/DotoriScene.unity"
/// </summary>
public static class DotoriFastBuilder
{
    public static void BuildFromCommandLine()
    {
        string outputPath = GetArgValue("-buildOutput");
        if (string.IsNullOrWhiteSpace(outputPath))
            outputPath = "Builds/dotori_dev/dotori_dev.exe";

        string scenesArg = GetArgValue("-buildScenes");
        string[] scenes = ResolveScenes(scenesArg);
        if (scenes.Length == 0)
        {
            Debug.LogError("[DotoriFastBuilder] 빌드할 씬이 없습니다.");
            EditorApplication.Exit(1);
            return;
        }

        string fullOutputPath = Path.GetFullPath(outputPath);
        string outputDir = Path.GetDirectoryName(fullOutputPath);
        if (!string.IsNullOrEmpty(outputDir))
            Directory.CreateDirectory(outputDir);

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = fullOutputPath,
            target = BuildTarget.StandaloneWindows64,
            // 빠른 빌드를 위해 Development + 비압축(Compression 플래그 미사용)으로 패키징
            options = BuildOptions.Development
        };

        Debug.Log($"[DotoriFastBuilder] 빠른 빌드 시작: {fullOutputPath}\nScenes: {string.Join(", ", scenes)}");
        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            double sizeMb = summary.totalSize / (1024.0 * 1024.0);
            Debug.Log($"[DotoriFastBuilder] 빌드 성공! 경로: {summary.outputPath} | 크기: {sizeMb:F1} MB | 소요: {summary.totalTime.TotalSeconds:F1}초");
        }
        else
        {
            Debug.LogError($"[DotoriFastBuilder] 빌드 실패: {summary.result} (Errors: {summary.totalErrors}, Warnings: {summary.totalWarnings})");
            EditorApplication.Exit(1);
        }
    }

    private static string[] ResolveScenes(string scenesArg)
    {
        if (!string.IsNullOrWhiteSpace(scenesArg))
        {
            string[] split = scenesArg
                .Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToArray();

            var valid = new List<string>();
            foreach (string scenePath in split)
            {
                if (File.Exists(scenePath))
                    valid.Add(scenePath);
                else
                    Debug.LogError($"[DotoriFastBuilder] 지정된 씬을 찾을 수 없습니다: {scenePath}");
            }
            return valid.ToArray();
        }

        return EditorBuildSettings.scenes
            .Where(s => s.enabled && !string.IsNullOrEmpty(s.path))
            .Select(s => s.path)
            .ToArray();
    }

    private static string GetArgValue(string argName)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], argName, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
