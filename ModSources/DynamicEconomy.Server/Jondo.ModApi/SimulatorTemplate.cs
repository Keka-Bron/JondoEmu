using System.Collections.Generic;

namespace Jondo.ModApi;

public record SimulatorTemplate(int Gid, int Level, IReadOnlyList<SimulatorTemplateLine> Lines);
