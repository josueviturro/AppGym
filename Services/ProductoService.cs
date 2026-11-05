using System.Collections.Generic;

namespace AppGym
{
    public class ProductoService
    {
        private readonly CatalogoTabla _tabla = new("productos");

        public List<Producto> GetAll() =>
            _tabla.GetAll().ConvertAll(f => new Producto { Id = f.Id, Nombre = f.Nombre, Precio = f.Precio });

        public void Create(Producto producto) => producto.Id = _tabla.Create(producto.Nombre, producto.Precio);

        public void Update(Producto producto) => _tabla.Update(producto.Id!, producto.Nombre, producto.Precio);

        public void Delete(string id) => _tabla.Delete(id);
    }
}
