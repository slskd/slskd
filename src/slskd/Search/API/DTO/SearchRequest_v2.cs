// <copyright file="SearchRequest_v2.cs" company="JP Dillingham">
//           ▄▄▄▄     ▄▄▄▄     ▄▄▄▄
//     ▄▄▄▄▄▄█  █▄▄▄▄▄█  █▄▄▄▄▄█  █
//     █__ --█  █__ --█    ◄█  -  █
//     █▄▄▄▄▄█▄▄█▄▄▄▄▄█▄▄█▄▄█▄▄▄▄▄█
//   ┍━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━ ━━━━ ━  ━┉   ┉     ┉
//   │ Copyright (c) JP Dillingham.
//   │
//   │ This program is free software: you can redistribute it and/or modify
//   │ it under the terms of the GNU Affero General Public License as published
//   │ by the Free Software Foundation, version 3.
//   │
//   │ This program is distributed in the hope that it will be useful,
//   │ but WITHOUT ANY WARRANTY; without even the implied warranty of
//   │ MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//   │ GNU Affero General Public License for more details.
//   │
//   │ You should have received a copy of the GNU Affero General Public License
//   │ along with this program.  If not, see https://www.gnu.org/licenses/.
//   │
//   │ This program is distributed with Additional Terms pursuant to Section 7
//   │ of the AGPLv3.  See the LICENSE file in the root directory of this
//   │ project for the complete terms and conditions.
//   │
//   │ https://slskd.org
//   │
//   ├╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌ ╌ ╌╌╌╌ ╌
//   │ SPDX-FileCopyrightText: JP Dillingham
//   │ SPDX-License-Identifier: AGPL-3.0-only
//   ╰───────────────────────────────────────────╶──── ─ ─── ─  ── ──┈  ┈
// </copyright>

namespace slskd.Search;

using System;
using System.Collections.Generic;

public record SearchRequest_v2
{
    public enum TrackCountMode
    {
        Exact,
        AtLeast,
    }

    public enum MissingLengthMode
    {
        Pass,
        Fail,
    }

    public Guid Id { get; init; }
    public string Query { get; init; }
    public List<string> ExcludedTerms { get; init; }
    public List<TrackList> TrackLists { get; init; }
    public List<QualityProfile> QualityProfiles { get; init; }

    public record Options
    {
        public int? Timeout { get; init; }
        public Limits Limits { get; init; }
        public Filters Filters { get; init; }
        public Match Match { get; init; }
    }

    public record Match
    {
        public int? LengthTolerance { get; init; }
        public double? MinimumTitleSimilarity { get; init; }
        public TrackCountMode? TrackCount { get; init; }
        public int? MaximumMissingTracks { get; init; }
        public MissingLengthMode? MissingLength { get; init; }
        public double? MinimumConfidence { get; init; }
    }

    public record Limits
    {
        public int? Responses { get; init; }
        public int? Files { get; init; }
    }

    public record Filters
    {
        public int? MaximumQueueLength { get; init; }
        public int? MinimumUploadSpeed { get; init; }
        public int? MinimumFileCount { get; init; }
    }
}