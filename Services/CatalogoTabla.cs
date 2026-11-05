using System;
using System.Collections.Generic;

namespace AppGym
{
    // Planes y productos tienen la misma forma (id, nombre, precio): este acceso a datos
    // lo comparten los dos servicios.
    internal sealed class CatalogoTabla
    {
        private readonly string _tabla;

        public CatalogoTabla(string tabla) => _tabla = tabla;

        public List<(string Id, string Nombre, decimal Precio)> GetAll()
        {
            var lista = new List<(string, string, decimal)>();
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"SELECT id, nombre, precio FROM {_tabla} WHERE deleted = 0 ORDER BY nombre COLLATE NOCASE");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                lista.Add((Database.LeerTexto(r, "id") ?? "", Database.LeerTexto(r, "nombre") ?? "", Database.LeerMonto(r, "precio")));
            }
            return lista;
        }

        public string Create(string nombre, decimal precio)
        {
            ValidarNombreLibre(nombre, idPropio: null);

            var id = Database.NuevoId();
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"INSERT INTO {_tabla} (id, nombre, precio, updated_at, deleted, sync_pendiente) VALUES ($id, $nombre, $precio, $upd, 0, 1)",
                ("$id", id), ("$nombre", nombre), ("$precio", Database.Monto(precio)), ("$upd", Database.AhoraUtc()));
            cmd.ExecuteNonQuery();
            return id;
        }

        public void Update(string id, string nombre, decimal precio)
        {
            ValidarNombreLibre(nombre, idPropio: id);

            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"UPDATE {_tabla} SET nombre = $nombre, precio = $precio, updated_at = $upd, sync_pendiente = 1 WHERE id = $id",
                ("$id", id), ("$nombre", nombre), ("$precio", Database.Monto(precio)), ("$upd", Database.AhoraUtc()));
            cmd.ExecuteNonQuery();
        }

        public void Delete(string id)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"UPDATE {_tabla} SET deleted = 1, updated_at = $upd, sync_pendiente = 1 WHERE id = $id",
                ("$id", id), ("$upd", Database.AhoraUtc()));
            cmd.ExecuteNonQuery();
        }

        private void ValidarNombreLibre(string nombre, string? idPropio)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"SELECT COUNT(*) FROM {_tabla} WHERE deleted = 0 AND nombre = $nombre COLLATE NOCASE AND ($id IS NULL OR id <> $id)",
                ("$nombre", nombre), ("$id", idPropio));
            if (Convert.ToInt64(cmd.ExecuteScalar()) > 0)
                throw new InvalidOperationException($"Ya existe \"{nombre}\".");
        }
    }
}
