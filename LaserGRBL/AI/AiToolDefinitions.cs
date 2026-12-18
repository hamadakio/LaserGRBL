using System.Collections.Generic;

namespace LaserGRBL.AI
{
    public static class AiToolDefinitions
    {
        public static List<AiToolDefinition> GetAll()
        {
            return new List<AiToolDefinition>
            {
                new AiToolDefinition
                {
                    Name = "get_workspace_state",
                    Description = "Retorna o estado atual do LaserGRBL: conexão, status da máquina, dimensões da mesa, MaxPWM, perfil do laser, imagem selecionada, dimensões/limites do trabalho carregado e configuração atual do corte em volta.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>(), new string[0])
                },
                new AiToolDefinition
                {
                    Name = "list_materials",
                    Description = "Pesquisa materiais na biblioteca local (AiMaterials + MaterialDB) por nome ou espessura (ex: 'MDF 3mm', 'compensado', 'acrilico', 'couro') para obter velocidades, potências e passadas recomendadas de gravação e corte.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "query", Prop("string", "Termo de busca do material/espessura (vazio retorna todos os materiais disponíveis).") }
                    }, new string[0])
                },
                new AiToolDefinition
                {
                    Name = "save_material_preset",
                    Description = "Salva ou atualiza um preset de material na biblioteca do usuário para reutilização futura.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "name", Prop("string", "Nome do material (ex: 'MDF 3mm', 'Acrílico Preto 3mm').") },
                        { "category", Prop("string", "Categoria: Madeira, Acrílico, Couro, Papel, Metal, Pedra ou Outro.") },
                        { "thickness_mm", Prop("number", "Espessura em mm.") },
                        { "engrave_speed", Prop("integer", "Velocidade de gravação em mm/min.") },
                        { "engrave_max_power_pct", Prop("integer", "Potência máxima de gravação em % (1..100).") },
                        { "engrave_min_power_pct", Prop("integer", "Potência mínima de gravação em % (0..100).") },
                        { "engrave_mode", Prop("string", "Modo do laser na gravação: M3 ou M4.") },
                        { "cut_speed", Prop("integer", "Velocidade de corte em mm/min.") },
                        { "cut_power_pct", Prop("integer", "Potência de corte em % (1..100).") },
                        { "cut_passes", Prop("integer", "Número de passadas de corte.") },
                        { "cut_air_assist", Prop("boolean", "Se recomenda air assist no corte.") },
                        { "notes", Prop("string", "Observações de foco, ventilação ou acabamento.") }
                    }, new[] { "name" })
                },
                new AiToolDefinition
                {
                    Name = "configure_image_engraving",
                    Description = "Configura e gera no preview da mesa a gravação da imagem atualmente carregada (sem mover o laser físico). Preserva o corte em volta existente se preserve_cut_around for true.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "speed_mm_min", Prop("integer", "Velocidade de gravação em mm/min (ex: 4000).") },
                        { "max_power_pct", Prop("integer", "Potência máxima do laser em % (1..100, ex: 40).") },
                        { "min_power_pct", Prop("integer", "Potência mínima do laser em % (0..100, padrão 0).") },
                        { "laser_mode", Prop("string", "Modo do laser: M4 (potência dinâmica, recomendado para gravação) ou M3 (potência constante).") },
                        { "tool", Prop("string", "Modo de conversão: Line2Line (escala de cinza/fotos), Dithering (pontilhado), Vectorize (logos/traços) ou Centerline.") },
                        { "quality_lines_mm", Prop("number", "Qualidade/resolução em linhas por mm (1..20, padrão 8).") },
                        { "width_mm", Prop("number", "Largura desejada na mesa em mm (se omitido, mantém atual ou proporcional).") },
                        { "height_mm", Prop("number", "Altura desejada na mesa em mm (se omitido, mantém proporção da imagem).") },
                        { "offset_x_mm", Prop("number", "Posição X inicial na mesa em mm (padrão 0).") },
                        { "offset_y_mm", Prop("number", "Posição Y inicial na mesa em mm (padrão 0).") },
                        { "brightness", Prop("integer", "Brilho da imagem (0..200, padrão 100).") },
                        { "contrast", Prop("integer", "Contraste da imagem (0..200, padrão 100).") },
                        { "preserve_cut_around", Prop("boolean", "Se true (padrão), reaplica o corte em volta se já estiver ativo.") }
                    }, new[] { "speed_mm_min", "max_power_pct" })
                },
                new AiToolDefinition
                {
                    Name = "configure_cut_around",
                    Description = "Configura o corte opcional em volta do trabalho atual na mesa (executado SEMPRE após a gravação). Atualiza apenas o preview na mesa.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "enabled", Prop("boolean", "true para habilitar corte em volta, false para desabilitar.") },
                        { "shape", Prop("string", "Formato do corte: Rectangle, RoundedRectangle, Circle, Ellipse ou Contour.") },
                        { "margin_mm", Prop("number", "Margem em mm ao redor da imagem (use 0 para ficar exatamente do tamanho da imagem, ou 2.0 para folga).") },
                        { "corner_radius_mm", Prop("number", "Raio dos cantos em mm (para RoundedRectangle).") },
                        { "speed_mm_min", Prop("integer", "Velocidade de corte em mm/min (ex: 180).") },
                        { "power_pct", Prop("integer", "Potência do laser no corte em % (1..100, ex: 98).") },
                        { "passes", Prop("integer", "Número de passadas de corte (padrão 1).") },
                        { "laser_mode", Prop("string", "Modo do laser no corte: M3 (recomendado para corte) ou M4.") },
                        { "z_step_mm", Prop("number", "Descida em Z por passada em mm (padrão 0).") },
                        { "air_assist", Prop("boolean", "Ativar M8/M9 para air assist durante o corte.") }
                    }, new[] { "enabled" })
                },
                new AiToolDefinition
                {
                    Name = "position_job",
                    Description = "Reposiciona, centraliza na mesa, rotaciona ou retorna à origem (0,0) o trabalho atual na visualização da mesa.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "center_on_bed", Prop("boolean", "Se true, centraliza o trabalho no meio da mesa configurada.") },
                        { "reset_to_origin", Prop("boolean", "Se true, move o canto inferior esquerdo para X0 Y0.") },
                        { "move_to_x_mm", Prop("number", "Move para coordenada X específica em mm.") },
                        { "move_to_y_mm", Prop("number", "Move para coordenada Y específica em mm.") },
                        { "translate_dx_mm", Prop("number", "Deslocamento relativo em X (mm).") },
                        { "translate_dy_mm", Prop("number", "Deslocamento relativo em Y (mm).") },
                        { "rotate_deg", Prop("number", "Rotação em graus (ex: 90, -90, 180).") }
                    }, new string[0])
                },
                new AiToolDefinition
                {
                    Name = "create_quick_shape",
                    Description = "Cria uma forma vetorial rápida (retângulo, círculo, polígono, estrela ou texto) na mesa sem precisar de arquivo externo.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "shape", Prop("string", "Rectangle, Circle, Polygon, Star ou Text.") },
                        { "width_mm", Prop("number", "Largura (Rectangle).") },
                        { "height_mm", Prop("number", "Altura (Rectangle).") },
                        { "diameter_mm", Prop("number", "Diâmetro (Circle).") },
                        { "radius_mm", Prop("number", "Raio (Polygon/Star).") },
                        { "sides", Prop("integer", "Número de lados/pontas (Polygon/Star).") },
                        { "text", Prop("string", "Texto a gravar/cortar (Text).") },
                        { "speed_mm_min", Prop("integer", "Velocidade em mm/min.") },
                        { "power_pct", Prop("integer", "Potência em % (1..100).") },
                        { "passes", Prop("integer", "Número de passadas.") },
                        { "laser_mode", Prop("string", "M3 ou M4.") }
                    }, new[] { "shape", "speed_mm_min", "power_pct" })
                },
                new AiToolDefinition
                {
                    Name = "create_material_test_grid",
                    Description = "Gera uma matriz de teste de velocidade x potência na mesa para calibrar um novo material.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "title", Prop("string", "Título gravado acima da grade (ex: 'MDF 3MM').") },
                        { "mode", Prop("string", "Fill (gravação) ou Line (corte).") },
                        { "columns", Prop("integer", "Quantidade de colunas de velocidade (2..10).") },
                        { "rows", Prop("integer", "Quantidade de linhas de potência (2..10).") },
                        { "min_speed", Prop("integer", "Velocidade mínima (mm/min).") },
                        { "max_speed", Prop("integer", "Velocidade máxima (mm/min).") },
                        { "min_power_pct", Prop("integer", "Potência mínima (%).") },
                        { "max_power_pct", Prop("integer", "Potência máxima (%).") },
                        { "passes", Prop("integer", "Número de passadas por quadrado.") }
                    }, new[] { "mode", "min_speed", "max_speed", "min_power_pct", "max_power_pct" })
                },
                new AiToolDefinition
                {
                    Name = "request_framing",
                    Description = "SOLICITA CONFIRMAÇÃO do usuário para movimentar o laser ao redor da área do trabalho (mostrar a área / framing com laser guia fraco). NÃO executa o movimento imediatamente; sempre aguarda confirmação.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "mode", Prop("string", "BoundingBox (retângulo envolvente) ou RubberBand (contorno real).") },
                        { "speed_mm_min", Prop("integer", "Velocidade de deslocamento do enquadramento em mm/min (padrão 2000).") },
                        { "guide_power_s", Prop("integer", "Potência S baixa do feixe guia (0..50, padrão 2).") },
                        { "loops", Prop("integer", "Número de voltas ao redor da peça (padrão 1).") }
                    }, new string[0])
                },
                new AiToolDefinition
                {
                    Name = "request_start_job",
                    Description = "SOLICITA CONFIRMAÇÃO do usuário para iniciar a execução real da gravação e/ou corte na máquina conectada. NÃO inicia imediatamente; sempre aguarda confirmação.",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>(), new string[0])
                },
                new AiToolDefinition
                {
                    Name = "request_machine_action",
                    Description = "SOLICITA CONFIRMAÇÃO do usuário para executar um comando de controle físico da máquina: Home ($H), Unlock ($X), GoOrigin (ir para X0 Y0) ou GoCenter (ir para o centro da peça).",
                    ParametersSchema = ObjectSchema(new Dictionary<string, object>
                    {
                        { "action", Prop("string", "Home, Unlock, GoOrigin ou GoCenter.") }
                    }, new[] { "action" })
                }
            };
        }

        private static Dictionary<string, object> ObjectSchema(Dictionary<string, object> properties, string[] required)
        {
            Dictionary<string, object> schema = new Dictionary<string, object>();
            schema["type"] = "object";
            schema["properties"] = properties;
            if (required != null && required.Length > 0)
                schema["required"] = required;
            return schema;
        }

        private static Dictionary<string, object> Prop(string type, string description)
        {
            return new Dictionary<string, object>
            {
                { "type", type },
                { "description", description }
            };
        }
    }
}
