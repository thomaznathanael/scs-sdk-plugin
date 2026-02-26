using System;
using System.IO.MemoryMappedFiles;
using SCSSdkClient.Object;

namespace SCSSdkClient {

    /// <summary>
    ///     Manage the shared memory
    /// </summary>
    public class SharedMemory {

        /// <summary>
        ///     size of the shared memory in bytes
        /// </summary>
        private const uint defaultMapSize = 32 * 1024;
        private const string defaultCustomInputMap = "Local\\SCSCustomInput";
        private const uint defaultCustomInputMapSize = 1024;
        private const int customInputAxisCount = 8;
        private const int customInputButtonCount = 32;
        private const int customInputEnabledOffset = 0;
        private const int customInputAxisOffset = 4;
        private const int customInputButtonOffset = customInputAxisOffset + (customInputAxisCount * 4);

        /// <summary>
        ///     holds the byte to object convert class
        /// </summary>
        private readonly SCSSdkConvert _sdkconvert = new SCSSdkConvert();

        /// <summary>
        ///     memory mapped file
        /// </summary>
        private MemoryMappedFile _memoryMappedHandle;

        /// <summary>
        ///     memory mapped view accessor
        /// </summary>
        private MemoryMappedViewAccessor _memoryMappedView;
        private MemoryMappedFile _customInputMappedHandle;
        private MemoryMappedViewAccessor _customInputMappedView;

        /// <summary>
        ///     Could we create a memory view on the memory map
        /// </summary>
        public bool Hooked { get; private set; }

        /// <summary>
        ///     if we can't create a memory view hold the exception
        /// </summary>
        public Exception HookException { get; private set; }

        /// <summary>
        ///     raw byte data of the memory map
        /// </summary>
        public byte[] RawData { get; private set; }

        /// <summary>
        ///     create/connect to a shared memory file
        /// </summary>
        /// <param name="map">Map location string</param>
        public void Connect(string map) => Connect(map, defaultMapSize);

        /// <summary>
        ///     create/connect to a shared memory file
        /// </summary>
        /// <param name="map">map location string</param>
        /// <param name="mapSize">size of the map</param>
        public void Connect(string map, uint mapSize) {
            if (Hooked) {
                Disconnect();
            }

            // Reset any errors
            HookException = null;

            try {
                RawData = new byte[mapSize];

                // Open the map and create a "memory view" at the begin (byte 0)
                _memoryMappedHandle = MemoryMappedFile.CreateOrOpen(map, mapSize, MemoryMappedFileAccess.ReadWrite);
                _memoryMappedView = _memoryMappedHandle.CreateViewAccessor(0, mapSize);
                EnsureCustomInputConnected();

                // Mark as a success.
                Hooked = true;
            } catch (Exception e) {
                // We were unable to hook onto the map.
                Hooked = false;
                HookException = e;
            }
        }

        /// <summary>
        ///     close the memory view and handle
        /// </summary>
        public void Disconnect() {
            Hooked = false;

            _memoryMappedView?.Dispose();
            _memoryMappedHandle?.Dispose();
            _memoryMappedView = null;
            _memoryMappedHandle = null;

            _customInputMappedView?.Dispose();
            _customInputMappedHandle?.Dispose();
            _customInputMappedView = null;
            _customInputMappedHandle = null;
        }

        /// <summary>
        ///     read data from memory and update object
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public SCSTelemetry Update<T>() {
            Update();

            // Convert the data to our object.
            return ToObject<T>(RawData);
        }

        /// <summary>
        ///     reread data from memory view
        /// </summary>
        public void Update() {
            if (!Hooked || _memoryMappedView == null) {
                return;
            }

            // Re-read data from the view.
            _memoryMappedView.ReadArray(0, RawData, 0, RawData.Length);
        }

        /// <summary>
        ///     Enable/disable forwarding custom inputs from this map to the game.
        /// </summary>
        public void SetCustomInputEnabled(bool enabled) {
            if (!EnsureCustomInputConnected() || _customInputMappedView == null) {
                return;
            }

            _customInputMappedView.Write(customInputEnabledOffset, (byte) (enabled ? 1 : 0));
        }

        /// <summary>
        ///     Set one custom axis value.
        /// </summary>
        public void SetCustomInputAxis(int index, float value) {
            if (!EnsureCustomInputConnected() || _customInputMappedView == null) {
                return;
            }

            if (index < 0 || index >= customInputAxisCount) {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            _customInputMappedView.Write(customInputAxisOffset + (index * 4), value);
        }

        /// <summary>
        ///     Set one custom button value.
        /// </summary>
        public void SetCustomInputButton(int index, bool pressed) {
            if (!EnsureCustomInputConnected() || _customInputMappedView == null) {
                return;
            }

            if (index < 0 || index >= customInputButtonCount) {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            _customInputMappedView.Write(customInputButtonOffset + index, (byte) (pressed ? 1 : 0));
        }

        /// <summary>
        ///     Bulk-write custom axis values.
        /// </summary>
        public void SetCustomInputAxes(float[] values) {
            if (values == null) {
                throw new ArgumentNullException(nameof(values));
            }

            var count = values.Length < customInputAxisCount ? values.Length : customInputAxisCount;
            for (var i = 0; i < count; i++) {
                SetCustomInputAxis(i, values[i]);
            }
        }

        /// <summary>
        ///     Bulk-write custom button values.
        /// </summary>
        public void SetCustomInputButtons(bool[] values) {
            if (values == null) {
                throw new ArgumentNullException(nameof(values));
            }

            var count = values.Length < customInputButtonCount ? values.Length : customInputButtonCount;
            for (var i = 0; i < count; i++) {
                SetCustomInputButton(i, values[i]);
            }
        }

        public void RefreshCustomInput(SCSTelemetry.Control.Custom customValues) {
            if (customValues == null || !EnsureCustomInputConnected() || _customInputMappedView == null) {
                return;
            }

            byte enabled = 0;
            _customInputMappedView.Read(customInputEnabledOffset, out enabled);
            customValues.Enabled = enabled > 0;

            if (customValues.Axes == null || customValues.Axes.Length != customInputAxisCount) {
                customValues.Axes = new float[customInputAxisCount];
            }

            if (customValues.Buttons == null || customValues.Buttons.Length != customInputButtonCount) {
                customValues.Buttons = new bool[customInputButtonCount];
            }

            for (var i = 0; i < customInputAxisCount; i++) {
                float value = 0;
                _customInputMappedView.Read(customInputAxisOffset + (i * 4), out value);
                customValues.Axes[i] = value;
            }

            for (var i = 0; i < customInputButtonCount; i++) {
                byte value = 0;
                _customInputMappedView.Read(customInputButtonOffset + i, out value);
                customValues.Buttons[i] = value > 0;
            }
        }

        private bool EnsureCustomInputConnected() {
            if (_customInputMappedView != null) {
                return true;
            }

            try {
                _customInputMappedHandle = MemoryMappedFile.CreateOrOpen(defaultCustomInputMap, defaultCustomInputMapSize, MemoryMappedFileAccess.ReadWrite);
                _customInputMappedView = _customInputMappedHandle.CreateViewAccessor(0, defaultCustomInputMapSize);
                return true;
            } catch {
                _customInputMappedView = null;
                _customInputMappedHandle = null;
                return false;
            }
        }

        /// <summary>
        ///     Cast a set of bytes to a managed C# object.
        /// </summary>
        /// <typeparam name="T">Managed C# object type</typeparam>
        /// <param name="structureDataBytes">Bytes array</param>
        /// <returns>Managed object from given bytes</returns>
        protected SCSTelemetry ToObject<T>(byte[] structureDataBytes) => _sdkconvert.Convert(structureDataBytes);
    }
}
