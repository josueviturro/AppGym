using System.Collections.Generic;

namespace AppGym
{
    public class PlanService
    {
        private readonly CatalogoTabla _tabla = new("planes");

        public List<Plan> GetAll() =>
            _tabla.GetAll().ConvertAll(f => new Plan { Id = f.Id, Nombre = f.Nombre, Precio = f.Precio });

        public void Create(Plan plan) => plan.Id = _tabla.Create(plan.Nombre, plan.Precio);

        public void Update(Plan plan) => _tabla.Update(plan.Id!, plan.Nombre, plan.Precio);

        public void Delete(string id) => _tabla.Delete(id);
    }
}
