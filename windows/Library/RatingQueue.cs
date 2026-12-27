using System;
using System.Threading.Tasks;

namespace Luce
{
    // Enqueue and commit on the dispatcher. Only the file operation runs on a worker.
    sealed class RatingQueue
    {
        readonly Action<Photo, Exception> reportError;
        Task tail = Task.FromResult(0);
        public bool IsSaving { get { return !tail.IsCompleted; } }

        public RatingQueue(Action<Photo, Exception> reportError)
        {
            this.reportError = reportError;
        }

        public async Task DrainAsync()
        {
            while (IsSaving) await tail;
        }

        public void Set(Photo photo, int stars)
        {
            if (photo.IsCamera) return;
            photo = photo.Jpeg;
            if (photo.Partner != null) photo.Partner.EditRating(stars);
            int revision = photo.EditRating(stars);
            tail = SaveAsync(tail, photo, stars, revision, null);
        }

        public Task<bool> ApplySuggestionAsync(Photo photo, int stars, int revision, Func<bool> matchesFile)
        {
            if (photo.IsCamera || photo != photo.Jpeg || matchesFile == null) return Task.FromResult(false);
            var pending = SaveAsync(tail, photo, stars, revision, matchesFile);
            tail = pending;
            return pending;
        }

        async Task<bool> SaveAsync(Task previous, Photo photo, int stars, int revision, Func<bool> matchesFile)
        {
            var raw = photo.Partner;
            int rawRevision = raw == null ? 0 : raw.Revision;
            await previous;
            // Rapid key presses supersede pending edits, including a review of an older revision.
            if (photo.Revision != revision || (raw != null && raw.Revision != rawRevision)) return false;
            bool suggested = matchesFile != null;
            if (suggested && !photo.Unrated) return false;
            try
            {
                long rawBytes = 0;
                long bytes = await Task.Run(() =>
                {
                    if (suggested && !matchesFile()) return -1L;
                    return raw == null ? Rating.Save(photo.FileName, stars) :
                        Rating.SavePair(photo.FileName, raw.FileName, stars, out rawBytes);
                });
                if (bytes < 0) return false;
                photo.ConfirmRating(stars, bytes);
                if (raw != null)
                {
                    raw.ConfirmRating(stars, rawBytes);
                    if (suggested && raw.Revision == rawRevision) raw.EditRating(stars);
                }
                if (suggested && photo.Revision == revision) photo.EditRating(stars);
                return true;
            }
            catch (Exception error)
            {
                if (!suggested && photo.Revision == revision)
                {
                    photo.RestoreRating();
                    if (raw != null && raw.Revision == rawRevision) raw.RestoreRating();
                    reportError(photo, error);
                }
                return false;
            }
        }
    }
}
