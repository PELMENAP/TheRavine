using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;

[Category("Assets")]
public class ReleaseBuildTests
{
    // An asmdef cannot reference the predefined Assembly-CSharp-Editor assembly.
    private static MethodInfo Method(string name) =>
        Type.GetType("ReleaseBuild, Assembly-CSharp-Editor", true).GetMethod(name);

    [Test]
    public void ProductionScenesHavePublicStartupAndMenuResources() =>
        Method("ValidateStartup").Invoke(null, null);

    [Test]
    public void RejectsWrongVersionSceneOrderAndDevelopmentFlags()
    {
        var scenes = new[] { "Assets/Scenes/Menu.unity", "Assets/Scenes/Main_game 1/FirstAct.unity" };
        var validate = Method("Validate");
        void Check(string version, BuildOptions extra) =>
            validate.Invoke(null, new object[] { version, scenes, BuildOptions.StrictMode | extra });
        void Reject(string version, BuildOptions extra) =>
            Assert.IsInstanceOf<BuildFailedException>(
                Assert.Throws<TargetInvocationException>(() => Check(version, extra)).InnerException);

        Check("0.2.0", BuildOptions.None);
        Reject("0.1.0", BuildOptions.None);
        Reject("0.2.0", BuildOptions.Development);
        Reject("0.2.0", BuildOptions.AllowDebugging);
        Reject("0.2.0", BuildOptions.IncludeTestAssemblies);
        Array.Reverse(scenes);
        Reject("0.2.0", BuildOptions.None);
    }
}
