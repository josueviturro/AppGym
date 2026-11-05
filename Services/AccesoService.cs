using System;
using System.Collections.Generic;

namespace AppGym
{
    public class AccesoService
    {
        public void Registrar(Acceso acceso)
        {
            acceso.Id = Database.NuevoId();

            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion, @"
INSERT INTO accesos (id, socio_dni, socio_nombre, dni_ingresado, fecha, concedido, motivo, updated_at, deleted, sync_pendiente)
VALUES ($id, $dni, $nombre, $ingresado, $fecha, $ok, $motivo, $upd, 0, 1)",
                ("$id", acceso.Id),
                ("$dni", acceso.SocioDni),
                ("$nombre", acceso.SocioNombre),
                ("$ingresado", acceso.DniIngresado),
                ("$fecha", Database.FechaHora(acceso.Fecha)),
                ("$ok", acceso.Concedido ? 1 : 0),
                ("$motivo", acceso.Motivo),
                ("$upd", Database.AhoraUtc()));
            cmd.ExecuteNonQuery();
        }

        public List<Acceso> GetUltimosPorDni(string dni, int cantidad)
        {
            var lista = new List<Acceso>();
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion, @"
SELECT id, socio_dni, socio_nombre, dni_ingresado, fecha, concedido, motivo FROM accesos
WHERE deleted = 0 AND socio_dni = $dni ORDER BY fecha DESC LIMIT $n",
                ("$dni", dni), ("$n", cantidad));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                lista.Add(new Acceso
                {
                    Id = Database.LeerTexto(r, "id"),
                    SocioDni = Database.LeerTexto(r, "socio_dni"),
                    SocioNombre = Database.LeerTexto(r, "socio_nombre"),
                    DniIngresado = Database.LeerTexto(r, "dni_ingresado") ?? "",
                    Fecha = Database.LeerFecha(r, "fecha") ?? DateTime.MinValue,
                    Concedido = Database.LeerBool(r, "concedido"),
                    Motivo = Database.LeerTexto(r, "motivo") ?? "",
                });
            }
            return lista;
        }
    }
}
