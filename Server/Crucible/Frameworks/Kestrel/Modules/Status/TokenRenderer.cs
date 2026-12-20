// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Frameworks.Kestrel.Modules.Status
{
    public static class TokenRenderer
    {
        public static string Render(
            string html,
            Dictionary<string, string> tokens)
        {
            if (String.IsNullOrEmpty(html))
            {
                return html;
            }

            if (tokens == null)
            {
                return html;
            }

            foreach (var token in tokens)
            {
                html = html.Replace(
                    $"{{{{{token.Key}}}}}",
                    token.Value ?? String.Empty);
            }

            return html;
        }
    }
}
