using System;
using System.Collections.Generic;

namespace Game.Core
{
    public sealed class Photo
    {
        internal Photo(int id, int species, PhotoScore score)
        {
            Id = id;
            Species = species;
            Score = score;
        }

        public int Id { get; }
        public int Species { get; }
        public PhotoScore Score { get; }
    }

    public sealed class PhotoAlbum
    {
        public const int SpeciesCount = 5;
        public const int Capacity = 24;
        private readonly List<Photo> _photos = new();
        private readonly Photo?[] _selections = new Photo?[SpeciesCount];
        private enum Stage { Shooting, Selecting, Submitted }

        private Stage _stage;

        public readonly struct Exposure
        {
            internal Exposure(PhotoAlbum album, int id, Photo? photo)
            {
                Album = album;
                Id = id;
                Photo = photo;
            }

            internal PhotoAlbum? Album { get; }
            internal int Id { get; }
            public Photo? Photo { get; }
        }

        public PhotoAlbum() => Photos = _photos.AsReadOnly();

        public IReadOnlyList<Photo> Photos { get; }
        public int Exposures { get; private set; }

        public int Total
        {
            get
            {
                var total = 0;
                foreach (var photo in _selections)
                {
                    total += photo?.Score.Total ?? 0;
                }

                return total;
            }
        }

        public Exposure? Prepare(IReadOnlyList<PhotoScore?> scores)
        {
            if (_stage != Stage.Shooting || Exposures == Capacity || scores.Count != SpeciesCount)
            {
                return null;
            }

            Photo? photo = null;
            var id = Exposures;
            for (var species = 0; species < scores.Count; species++)
            {
                if (scores[species] is PhotoScore score && (photo == null || score.Total > photo.Score.Total))
                {
                    photo = new Photo(id, species, score);
                }
            }

            return new Exposure(this, id, photo);
        }

        public bool Commit(Exposure exposure)
        {
            if (_stage != Stage.Shooting || exposure.Album != this || exposure.Id != Exposures)
            {
                return false;
            }

            if (exposure.Photo is Photo photo)
            {
                _photos.Add(photo);
            }

            Exposures++;
            return true;
        }

        public void BeginSelection()
        {
            if (_stage != Stage.Shooting)
            {
                return;
            }

            _stage = Stage.Selecting;
            foreach (var photo in _photos)
            {
                var selected = _selections[photo.Species];
                if (selected == null || photo.Score.Total > selected.Score.Total)
                {
                    _selections[photo.Species] = photo;
                }
            }
        }

        public void Submit()
        {
            if (_stage == Stage.Selecting)
            {
                _stage = Stage.Submitted;
            }
        }

        public Photo? Selected(int species) => ValidSpecies(species) ? _selections[species] : null;

        public bool Select(int species, int? photoId)
        {
            if (_stage != Stage.Selecting || !ValidSpecies(species))
            {
                return false;
            }

            if (photoId == null)
            {
                _selections[species] = null;
                return true;
            }

            var photo = _photos.Find(candidate => candidate.Id == photoId && candidate.Species == species);
            if (photo == null || _selections[species] == photo)
            {
                return false;
            }

            _selections[species] = photo;
            return true;
        }

        private static bool ValidSpecies(int species) => species >= 0 && species < SpeciesCount;
    }
}
