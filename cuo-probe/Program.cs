using System;
using System.Reflection;

internal static class Program
{
    private static void Main(string[] args)
    {
        Assembly asm = Assembly.LoadFrom(args[0]);

        Console.WriteLine("assembly: " + asm.GetName().Name + " " + asm.GetName().Version);

        foreach (Type type in asm.GetTypes())
        {
            if ((type.IsPublic || type.IsNestedPublic) == false)
            {
                continue;
            }

            Console.WriteLine();
            Console.WriteLine("public " + (type.IsValueType ? "struct " : "class ") + type.FullName);

            foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
            {
                Console.WriteLine("  field " + f.FieldType.Name + " " + f.Name + (f.IsStatic ? " static" : ""));
            }

            foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
            {
                Console.WriteLine("  prop  " + p.PropertyType.Name + " " + p.Name);
            }

            foreach (MethodInfo m in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (m.IsSpecialName)
                {
                    continue;
                }

                Console.WriteLine("  " + m.ReturnType.Name + " " + m.Name + "(" + m.GetParameters().Length + ")");
            }
        }
    }
}
