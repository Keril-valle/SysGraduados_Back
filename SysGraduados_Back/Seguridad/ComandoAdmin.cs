namespace SysGraduados_Back.Seguridad;

internal static class ComandoAdmin
{
    public static async Task<int> EjecutarAsync(CuentasAdmin cuentas, string[] argumentos)
    {
        if (argumentos.Length != 2)
        {
            Console.Error.WriteLine("Usá --crear-admin USUARIO o --desactivar-admin USUARIO.");
            return 2;
        }

        var usuario = argumentos[1];
        try
        {
            if (argumentos[0] == "--desactivar-admin")
            {
                Console.WriteLine(await cuentas.DesactivarAsync(usuario, CancellationToken.None)
                    ? "Cuenta desactivada y sesiones revocadas." : "La cuenta no está activa o no existe.");
                return 0;
            }

            if (Console.IsInputRedirected)
            {
                Console.Error.WriteLine("Introducí la contraseña en una terminal interactiva.");
                return 2;
            }

            Console.Write("Contraseña inicial (15 a 256 caracteres): ");
            var caracteres = new List<char>();
            while (true)
            {
                var tecla = Console.ReadKey(intercept: true);
                if (tecla.Key == ConsoleKey.Enter)
                    break;
                if (tecla.Key == ConsoleKey.Backspace && caracteres.Count > 0)
                    caracteres.RemoveAt(caracteres.Count - 1);
                else if (!char.IsControl(tecla.KeyChar) && caracteres.Count < 257)
                    caracteres.Add(tecla.KeyChar);
            }
            Console.WriteLine();
            var nueva = await cuentas.AprovisionarAsync(usuario, new string(caracteres.ToArray()), CancellationToken.None);
            Console.WriteLine(nueva ? "Cuenta Admin creada." : "La cuenta ya existe. Se conservó su contraseña.");
            return 0;
        }
        catch (ArgumentException error)
        {
            Console.Error.WriteLine(error.Message);
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            Console.Error.WriteLine("No se pudo guardar la cuenta. Revisá la conexión y la migración 011.");
        }
        return 1;
    }
}
